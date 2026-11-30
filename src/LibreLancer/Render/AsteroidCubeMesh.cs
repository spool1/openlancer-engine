using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using LibreLancer.Data.GameData.World;
using LibreLancer.Graphics;
using LibreLancer.Graphics.Vertices;
using LibreLancer.Resources;
using LibreLancer.Utf.Cmp;
using LibreLancer.Utf.Vms;

namespace LibreLancer.Render;

public struct CubeDrawcall
{
    public uint MaterialCrc;
    public int StartIndex;
    public int Count;
    public int BaseVertex;
}

public class AsteroidCubeMesh : IDisposable
{
    public VertexBuffer VertexBuffer;
    public ElementBuffer ElementBuffer;
    public CubeDrawcall[] Drawcalls;
    public float Radius;

    public AsteroidCubeMesh(VertexBuffer vertexBuffer, ElementBuffer elementBuffer, CubeDrawcall[] drawcalls,
        float radius)
    {
        VertexBuffer = vertexBuffer;
        ElementBuffer = elementBuffer;
        Drawcalls = drawcalls;
        Radius = radius;
    }

    public void Dispose()
    {
        VertexBuffer?.Dispose();
        ElementBuffer?.Dispose();
    }
}

public class AsteroidCubeMeshBuilder
{
    private List<VertexPositionNormalDiffuseTexture> verts = [];
    private List<ushort> indices = [];
    private List<int> hashes = [];
    private List<CubeDrawcall> cubeDrawCalls = [];
    private float radius = 0;

    public AsteroidCubeMesh CreateMesh(RenderContext context, AsteroidField field, ResourceManager resources)
    {
        var mesh = Build(field, ast =>
        {
            var model = (ModelFile) ast.Archetype!.ModelFile!.LoadFile(resources, MeshLoadMode.CPU)!.Drawable;
            var l0 = model.Levels[0]!;
            return (l0, resources.FindMeshData(l0.MeshCrc)!);
        });

        var cubeVbo = new VertexBuffer(context, typeof(VertexPositionNormalDiffuseTexture), mesh.Vertices.Length);
        var cubeIbo = new ElementBuffer(context, mesh.Indices.Length);
        cubeIbo.SetData(mesh.Indices);
        cubeVbo.SetData<VertexPositionNormalDiffuseTexture>(mesh.Vertices);
        cubeVbo.SetElementBuffer(cubeIbo);
        return new AsteroidCubeMesh(cubeVbo, cubeIbo, mesh.Drawcalls, mesh.Radius);
    }

    // The part of the cube mesh that the CPU makes: the vertices, the indices, the drawcalls and the radius.
    internal readonly record struct CubeMeshData(
        VertexPositionNormalDiffuseTexture[] Vertices,
        ushort[] Indices,
        CubeDrawcall[] Drawcalls,
        float Radius);

    // Makes the cube mesh on the CPU. level0 gives the level 0 of the model of a cube asteroid and its mesh data.
    internal CubeMeshData Build(AsteroidField field, Func<StaticAsteroid, (VMeshRef Level, VMeshData Mesh)> level0)
    {
        verts = [];
        indices = [];
        hashes = [];
        cubeDrawCalls = [];
        radius = 0;
        // Gather a list of all materials
        List<uint> matCrcs = [];

        if (field.AllowMultipleMaterials)
        {
            foreach (var ast in field.Cube!)
            {
                var (l0, vms) = level0(ast);

                for (int i = l0.StartMesh; i < l0.StartMesh + l0.MeshCount; i++)
                {
                    var m = vms.Meshes[i].MaterialCrc;
                    if (!matCrcs.Contains(m))
                        matCrcs.Add(m);
                }
            }
        }
        else
        {
            var (l0, vms) = level0(field.Cube![0]);
            matCrcs.Add(vms.Meshes[l0.StartMesh].MaterialCrc);
        }

        // Create the draw calls
        foreach (var mat in matCrcs)
        {
            var start = indices.Count;
            var newIndices = new List<int>();

            foreach (var ast in field.Cube)
            {
                var (l0, vms) = level0(ast);
                AddAsteroidToBuffer(ast, l0, vms, mat, matCrcs.Count == 1, newIndices, field.CubeSize);
            }

            var min = newIndices.Min();

            foreach (var i in newIndices)
            {
                indices.Add(checked((ushort) (i - min)));
            }

            var count = indices.Count - start;
            cubeDrawCalls.Add(new CubeDrawcall()
                { BaseVertex = min, MaterialCrc = mat, StartIndex = start, Count = count });
        }

        var mesh = new CubeMeshData(verts.ToArray(), indices.ToArray(), cubeDrawCalls.ToArray(), radius);

        // Memory cleanup
        verts = null!;
        indices = null!;
        cubeDrawCalls = null!;

        return mesh;
    }

    private VertexPositionNormalDiffuseTexture GetVertex(VMeshData vms, int index, ref Matrix4x4 world,
        ref Matrix4x4 normal)
    {
        VertexPositionNormalDiffuseTexture vert = new VertexPositionNormalDiffuseTexture
        {
            Position = vms.GetPosition(index),
            Normal = vms.VertexFormat.Normal ? vms.GetNormal(index) : Vector3.UnitY,
            Diffuse = vms.VertexFormat.Diffuse ? vms.GetDiffuse(index) : (VertexDiffuse) 0xFFFFFFFF,
            TextureCoordinate = vms.VertexFormat.TexCoords > 0 ? vms.GetTexCoord(index, 0) : Vector2.Zero
        };

        vert.Position = Vector3.Transform(vert.Position, world);
        vert.Normal = Vector3.TransformNormal(vert.Normal, normal);
        return vert;
    }

    private void AddAsteroidToBuffer(StaticAsteroid ast, VMeshRef l0, VMeshData vms, uint matCrc, bool singleMat,
        List<int> newIndices, int cubeSize)
    {
        var transform = new Transform3D(AsteroidFieldShared.CubeOffset(ast.Position, cubeSize), ast.Rotation).Matrix();
        var norm = transform;
        Matrix4x4.Invert(norm, out norm);
        norm = Matrix4x4.Transpose(norm);

        for (int i = l0.StartMesh; i < l0.StartMesh + l0.MeshCount; i++)
        {
            var m = vms.Meshes[i];
            if (m.MaterialCrc != matCrc && !singleMat) continue;
            var baseVertex = l0.StartVertex + m.StartVertex;
            var indexStart = m.TriangleStart;
            int indexCount = m.NumRefVertices;

            for (var j = indexStart; j < indexStart + indexCount; j++)
            {
                var idx = baseVertex + vms.Indices[j];
                var vtx = GetVertex(vms, idx, ref transform, ref norm);
                var hash = vtx.GetHashCode();
                var x = hashes.IndexOf(hash);

                if (x == -1 || verts[x] != vtx)
                {
                    x = verts.Count;
                    verts.Add(vtx);
                    hashes.Add(hash);
                    var d = vtx.Position.Length();
                    if (d > radius)
                        radius = d;
                }

                newIndices.Add(x);
            }
        }
    }
}
