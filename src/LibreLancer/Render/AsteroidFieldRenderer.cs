// MIT License - Copyright (c) Callum McGing
// This file is subject to the terms and conditions defined in
// LICENSE, which is part of this source code package

using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Threading.Tasks;
using LibreLancer.Data;
using LibreLancer.Data.GameData.World;
using LibreLancer.Graphics;
using LibreLancer.Graphics.Primitives;
using LibreLancer.Render.Materials;
using LibreLancer.Resources;
using LibreLancer.Utf.Cmp;
using LibreLancer.Utf.Mat;
using LibreLancer.Utf.Vms;

namespace LibreLancer.Render
{
    public class AsteroidFieldRenderer : IDisposable
    {
        private const int SIDES = 20;

        private AsteroidField field;
        private bool renderBand = false;
        private Matrix4x4 bandTransform;
        private OpenCylinder bandCylinder = null!;
        private Vector3 cameraPos;
        private float lightingRadius;
        private float renderDistSq;
        private Random rand = new();
        private SystemRenderer sys;
        private AsteroidBandMaterial bandMaterial = null!;
        private AsteroidCubeMesh cubeMesh = null!;

        private TextureShape billboardShape;

        // The end of a search of the cube or billboard places of a field.
        internal enum GridResult
        {
            // The search found each place.
            Complete,
            // The cube size gives no cube grid, so the search found no place.
            NoGrid,
            // The field has more places than the array. The search kept the places that it found first.
            ArrayFull,
        }

        // The problems of a field that the renderer logs. It logs each problem once for each field.
        [Flags]
        private enum FieldWarnings
        {
            NoCubeGrid = 1,
            NoBillboardGrid = 2,
            CubeArrayFull = 4,
            BillboardBufferFull = 8,
            TooManyBillboards = 16,
            DrawsSkipped = 32,
            CubeSearchLimited = 64,
        }

        private int warnings;

        // The cube task and the billboard task run at the same time. LogOnce lets them share the flags.
        private void WarnOnce(FieldWarnings warning, string text)
        {
            if (LogOnce.FirstTime(ref warnings, (int) warning))
            {
                FLLog.Warning("Asteroids", $"Field {field.Zone!.Nickname}: {text}");
            }
        }

        public AsteroidFieldRenderer(AsteroidField field, SystemRenderer sys)
        {
            this.field = field;
            this.sys = sys;
            // Set up renderDistSq
            var rdist = Math.Max(Math.Max(field.Zone!.Size.X, field.Zone.Size.Y), field.Zone.Size.Z);

            if (field.BillboardCount != -1)
            {
                SetBillboardShape();
                billboardCube = new AsteroidBillboard[field.BillboardCount];
                for (var i = 0; i < field.BillboardCount; i++)
                    billboardCube[i].Spawn(this);
                calculatedBillboards = new AsteroidBillboard[field.BillboardCount];
            }

            rdist += field.FillDist;
            renderDistSq = rdist * rdist;
            cubes = new CalculatedCube[AsteroidFieldShared.MaxDrawnCubes];

            if (field.Cube!.Count > 0)
            {
                cubeMesh = new AsteroidCubeMeshBuilder().CreateMesh(sys.RenderContext, field, sys.ResourceManager);
            }

            // Set up band
            if (field.Band == null ||
                (field.Zone.Shape != ShapeKind.Sphere && field.Zone.Shape != ShapeKind.Ellipsoid))
            {
                return;
            }

            bandMaterial = new AsteroidBandMaterial(sys.ResourceManager)
            {
                Texture = field.Band.Shape!,
                ColorShift = field.Band.ColorShift,
                TextureAspect = field.Band.TextureAspect
            };

            renderBand = true;
            bandCylinder = sys.ResourceManager.GetOpenCylinder(SIDES);
        }

        private void SetBillboardShape()
        {
            var col = new TexturePanelCollection();

            foreach (var f in field.TexturePanels)
            {
                f.Load(sys.ResourceManager);
                col.AddFile(f);
            }

            billboardShape = col.GetShape(field.BillboardShape);
        }

        public void Dispose()
        {
            cubeMesh?.Dispose();
        }

        private float lastFog = float.MaxValue;
        private ICamera _camera = null!;

        public void Update(ICamera camera)
        {
            _camera = camera;
            cameraPos = camera.Position;

            if (Vector3.DistanceSquared(cameraPos, field.Zone!.Position) <= renderDistSq)
            {
                if (field.Cube!.Count > 0)
                {
                    asteroidsTask = Task.Run(() => CalculateAsteroidsTask(camera));
                }

                if (field.BillboardCount != -1)
                {
                    billboardTask = Task.Run(() => CalculateBillboards(camera));
                }
            }
        }

        private static AsteroidExclusionZone? GetExclusionZone(AsteroidField field, Vector3 pt) =>
            field.ExclusionZones.FirstOrDefault(f => f.Zone!.ContainsPoint(pt));

        internal struct AsteroidBillboard : IComparable<AsteroidBillboard>
        {
            public Vector3 Position;
            public float Size;
            public int Texture;
            public float Distance;

            public void Spawn(AsteroidFieldRenderer r)
            {
                var p = new Vector3(
                    r.rand.NextFloat(-1, 1),
                    r.rand.NextFloat(-1, 1),
                    r.rand.NextFloat(-1, 1)
                );
                Position = (p * r.field.FillDist);
                Size = r.rand.NextFloat(r.field.BillboardSize.X, r.field.BillboardSize.Y) * 2;
                Texture = r.rand.Next(0, 3);
            }

            public int CompareTo(AsteroidBillboard other) => Distance.CompareTo(other.Distance);
        }

        /*
         * Asteroid billboards are generated in a cube of size fillDist * 2
         * This is up to billboard_count billboards
         * The billboards spawn from 110% of the distance to the center
         */
        private AsteroidBillboard[] billboardCube = null!;
        private AsteroidBillboard[] calculatedBillboards = null!;
        private AsteroidBillboard[] billboardBuffer = new AsteroidBillboard[9000];
        private int billboardCount = 0;
        private Task billboardTask = null!;

        private void CalculateBillboards(ICamera camera)
        {
            billboardCount = 0;
            var result = FindBillboards(field, camera.Position, billboardCube, billboardBuffer, out var checkCount);

            if (result == GridResult.NoGrid)
            {
                WarnOnce(FieldWarnings.NoBillboardGrid,
                    $"fill_dist {field.FillDist} is below 0.5, so the billboards have no grid. " +
                    "The field draws no billboards.");
                return;
            }

            if (result == GridResult.ArrayFull)
            {
                WarnOnce(FieldWarnings.BillboardBufferFull,
                    $"more than {billboardBuffer.Length} billboards are near the camera. Some billboards do not show.");
            }

            // This check almost never passes. When it passes, the cube code has a fault.
            if (checkCount > field.BillboardCount)
            {
                WarnOnce(FieldWarnings.TooManyBillboards, "Too many billboards in sort task");
                Array.Sort(billboardBuffer, 0, checkCount); // Get closest
                checkCount = field.BillboardCount;
            }

            // Cull the billboards that are not on screen
            for (var i = 0; i < checkCount; i++)
            {
                var billboard = billboardBuffer[i];
                var sphere = new BoundingSphere(billboard.Position, billboard.Size * 1.5f);

                if (!camera.FrustumCheck(sphere))
                {
                    continue;
                }

                calculatedBillboards[billboardCount++] = billboard;
            }
        }

        // Puts the billboards near the position into the buffer. These are the billboards within the fill distance in
        // the 27 cubes of the billboard grid around the position. Gives the count in found. A full buffer stops the
        // search.
        internal static GridResult FindBillboards(AsteroidField field, Vector3 position,
            AsteroidBillboard[] billboardCube, AsteroidBillboard[] buffer, out int found)
        {
            found = 0;

            if (!AsteroidFieldShared.TryGetCloseCube(position,
                    AsteroidFieldShared.BillboardCubeSize(field.FillDist), out var close))
            {
                return GridResult.NoGrid;
            }

            var checkRad = field.FillDist + field.BillboardSize.Y;

            for (var x = -1; x <= 1; x++)
            {
                for (var y = -1; y <= 1; y++)
                {
                    for (var z = -1; z <= 1; z++)
                    {
                        var center = close + new Vector3(x, y, z) * (field.FillDist * 2);

                        // early bail for billboards too far
                        if (Vector3.Distance(position, center) - checkRad > field.FillDist)
                        {
                            continue;
                        }

                        // bail billboards outside of zone - avoids popping
                        if (field.Zone!.ScaledDistance(center) > 1.1f)
                        {
                            continue;
                        }

                        // rotate
                        var rotation =
                            AsteroidCubeRotation.Default.GetRotation((int) (AsteroidFieldShared.PositionHash(center) *
                                                                            63));

                        for (var i = 0; i < billboardCube.Length; i++)
                        {
                            var spritepos = center + Vector3.Transform(billboardCube[i].Position, rotation);

                            // cull individual billboards too far
                            if (Vector3.Distance(position, spritepos) > field.FillDist)
                            {
                                continue;
                            }

                            if (found == buffer.Length)
                            {
                                return GridResult.ArrayFull;
                            }

                            buffer[found] = billboardCube[i];
                            buffer[found].Position = spritepos;
                            buffer[found++].Distance = Vector3.DistanceSquared(center, position);
                        }
                    }
                }
            }

            return GridResult.Complete;
        }

        internal struct CalculatedCube
        {
            public Vector3 pos;
            public Matrix4x4 tr;

            public CalculatedCube(Vector3 p, Transform3D r)
            {
                pos = p;
                tr = r.Matrix();
            }
        }

        private Task asteroidsTask = null!;
        private int cubeCount = -1;
        private CalculatedCube[] cubes;

        private void CalculateAsteroidsTask(ICamera cam)
        {
            cubeCount = 0;
            var result = FindCubes(field, cam, cubeMesh.Radius, lastFog, cubes, out var found);

            if (result == GridResult.NoGrid)
            {
                WarnOnce(FieldWarnings.NoCubeGrid,
                    $"cube_size {field.CubeSize} is below 1, so the field has no cube grid. The field draws no cubes.");
                return;
            }

            if (result == GridResult.ArrayFull)
            {
                WarnOnce(FieldWarnings.CubeArrayFull,
                    $"more than {cubes.Length} cubes are near the camera. The field draws only {cubes.Length} cubes.");
            }

            if (AsteroidFieldShared.CubeStepsAreLimited(field.FillDist, field.CubeSize))
            {
                WarnOnce(FieldWarnings.CubeSearchLimited,
                    $"cube_size {field.CubeSize} is small for fill_dist {field.FillDist}. The field draws only the " +
                    $"cubes within {AsteroidFieldShared.MaxCubeSteps} cubes of the camera.");
            }

            cubeCount = found;
        }

        // Puts the cubes near the camera into the array. A cube counts when its mesh can touch the sphere of the fill
        // distance and of the fog distance. Its center must also be in the zone, and the cube must be in view. An empty
        // cube and a cube in a hole do not count. Gives the count in found. A full array stops the search.
        internal static GridResult FindCubes(AsteroidField field, ICamera cam, float meshRadius, float fogDistance,
            CalculatedCube[] cubes, out int found)
        {
            found = 0;
            var position = cam.Position;

            if (!AsteroidFieldShared.TryGetCloseCube(position, field.CubeSize, out var close))
            {
                return GridResult.NoGrid;
            }

            var steps = AsteroidFieldShared.CubeSteps(field.FillDist, field.CubeSize);

            for (var x = -steps; x <= steps; x++)
            {
                for (var y = -steps; y <= steps; y++)
                {
                    for (var z = -steps; z <= steps; z++)
                    {
                        var center = close + new Vector3(x, y, z) * field.CubeSize;
                        var closestDistance = (Vector3.Distance(center, position) - meshRadius);

                        if (closestDistance >= field.FillDist || closestDistance >= fogDistance)
                        {
                            continue;
                        }

                        if (!field.Zone!.ContainsPoint(center))
                        {
                            continue;
                        }

                        var cubeSphere = new BoundingSphere(center, meshRadius);

                        if (!cam.FrustumCheck(cubeSphere))
                        {
                            continue;
                        }

                        if (!AsteroidFieldShared.CubeExists(center, field.EmptyCubeFrequency, out var tval))
                        {
                            continue;
                        }

                        if (GetExclusionZone(field, center) != null)
                        {
                            continue;
                        }

                        if (found == cubes.Length)
                        {
                            return GridResult.ArrayFull;
                        }

                        cubes[found++] =
                            new CalculatedCube(center, new Transform3D(center, field.CubeRotation!.GetRotation(tval)));
                    }
                }
            }

            return GridResult.Complete;
        }

        private Texture2D? billboardTex;

        private static readonly Vector2[][] billboardCoords =
        [
            [new Vector2(0.5f, 0.5f), new Vector2(0, 0), new Vector2(1, 0)],
            [new Vector2(0.5f, 0.5f), new Vector2(0, 0), new Vector2(0, 1)],
            [new Vector2(0.5f, 0.5f), new Vector2(0, 1), new Vector2(1, 1)],
            [new Vector2(0.5f, 0.5f), new Vector2(1, 0), new Vector2(1, 1)]
        ];

        public void Draw(ResourceManager res, SystemLighting lighting, CommandBuffer buffer, NebulaRenderer nr)
        {
            // Asteroids!
            if (Vector3.DistanceSquared(cameraPos, field.Zone!.Position) <= renderDistSq)
            {
                var fadeNear = field.FillDist - 100f;
                var fadeFar = field.FillDist;

                if (field.Cube!.Count > 0)
                {
                    if (cubeCount == -1)
                    {
                        return;
                    }

                    asteroidsTask.Wait();
                    var lt = RenderHelpers.ApplyLights(lighting, 0, cameraPos, field.FillDist, nr);
                    lt.Ambient += field.AmbientIncrease.Rgb;
                    lt.Ambient *= field.AmbientColor.Rgb;

                    if (lt.FogMode == FogModes.Linear)
                    {
                        lastFog = lt.FogRange.Y;
                    }
                    else
                    {
                        lastFog = float.MaxValue;
                    }

                    for (var j = 0; j < cubeCount; j++)
                    {
                        var center = cubes[j].pos;
                        var z = RenderHelpers.GetZ(cameraPos, center);
                        // The drawcalls of a cube use one world matrix.
                        var world = buffer.WorldBuffer.SubmitMatrix(ref cubes[j].tr);
                        var fade = Vector3.Distance(center, cameraPos) + cubeMesh.Radius >= fadeNear;

                        for (var i = 0; i < cubeMesh.Drawcalls.Length; i++)
                        {
                            var dc = cubeMesh.Drawcalls[i];
                            var mat = res.FindMaterial(dc.MaterialCrc);
                            bool added;

                            if (!fade)
                            {
                                added = buffer.AddCommand(
                                    mat!.Render,
                                    null,
                                    world,
                                    lt,
                                    cubeMesh.VertexBuffer,
                                    1.0f,
                                    PrimitiveTypes.TriangleList,
                                    dc.BaseVertex,
                                    dc.StartIndex,
                                    dc.Count / 3,
                                    SortLayers.OBJECT,
                                    0, null, 0, BasicMaterial.SetDc(field.DiffuseColor)
                                );
                            }
                            else
                            {
                                added = buffer.AddCommandFade(
                                    mat!.Render,
                                    world,
                                    lt,
                                    cubeMesh.VertexBuffer,
                                    PrimitiveTypes.TriangleList,
                                    dc.BaseVertex,
                                    dc.StartIndex,
                                    dc.Count / 3,
                                    SortLayers.OBJECT,
                                    new Vector2(fadeNear, fadeFar),
                                    z, 0, BasicMaterial.SetDc(field.DiffuseColor)
                                );
                            }

                            if (!added)
                            {
                                WarnOnce(FieldWarnings.DrawsSkipped, SkippedDraws);
                            }
                        }
                    }
                }

                if (field.BillboardCount != -1)
                {
                    var cameraLights = RenderHelpers.ApplyLights(lighting, 0, cameraPos, 1, nr);

                    if (billboardTex == null || billboardTex.IsDisposed)
                    {
                        billboardTex = (Texture2D?) res.FindTexture(billboardShape.Texture);
                    }

                    billboardTask.Wait();

                    for (var i = 0; i < billboardCount; i++)
                    {
                        var alpha = BillboardAlpha(Vector3.Distance(calculatedBillboards[i].Position, cameraPos));

                        if (alpha <= 0)
                        {
                            continue;
                        }

                        var coords = billboardCoords[calculatedBillboards[i].Texture];
                        var added = sys.Billboards.DrawTri(
                            billboardTex!,
                            calculatedBillboards[i].Position,
                            calculatedBillboards[i].Size,
                            new Color4(field.BillboardTint * cameraLights.Ambient, alpha),
                            coords[0], coords[2], coords[1],
                            0,
                            SortLayers.OBJECT
                        );

                        if (!added)
                        {
                            WarnOnce(FieldWarnings.DrawsSkipped, SkippedDraws);
                            break;
                        }
                    }
                }

            }

            // Band is last
            if (renderBand)
            {
                CalculateBandTransform();

                if (!_camera.FrustumCheck(new BoundingSphere(field.Zone.Position, lightingRadius)))
                {
                    return;
                }

                var bandHandle = buffer.WorldBuffer.SubmitMatrix(ref bandTransform);

                for (var i = 0; i < SIDES; i++)
                {
                    var p = bandCylinder.GetSidePosition(i);
                    var zcoord = RenderHelpers.GetZ(bandTransform, cameraPos, p);
                    p = Vector3.Transform(p, bandTransform);
                    var lt = RenderHelpers.ApplyLights(lighting, 0, p, lightingRadius, nr);

                    var canFogCullBand = lt.FogMode == FogModes.Linear &&
                                         (nr == null || nr.FogTransitionOpacity() >= 1f);

                    if (!canFogCullBand || Vector3.DistanceSquared(cameraPos, p) <=
                        (lightingRadius + lt.FogRange.Y) * (lightingRadius + lt.FogRange.Y))
                    {
                        buffer.AddCommand(bandMaterial, null, bandHandle, lt, bandCylinder.VertexBuffer, 1.0f,
                            PrimitiveTypes.TriangleList, 0, i * 6, 2, SortLayers.OBJECT, zcoord);
                    }
                }
            }
        }

        private const string SkippedDraws =
            "the renderer holds no more draws in this frame. Some asteroids or billboards do not show.";

        private void CalculateBandTransform()
        {
            Vector3 sz = Vector3.Zero;

            if (field.Zone!.Shape == ShapeKind.Sphere)
            {
                sz = new Vector3(field.Zone.Size.X);
            }
            else
            {
                sz = field.Zone.Size;
            }

            sz.X -= field.Band!.OffsetDistance;
            sz.Z -= field.Band.OffsetDistance;
            lightingRadius = Math.Max(sz.X, sz.Z);
            bandTransform = (
                Matrix4x4.CreateScale(sz.X, field.Band.Height / 2f, sz.Z) *
                field.Zone.RotationMatrix *
                Matrix4x4.CreateTranslation(field.Zone.Position)
            );
        }

        private float BillboardAlpha(float dist)
        {
            if (dist >= field.BillboardDistance)
            {
                // Fade out from billboard_distance to filldist
                return (field.FillDist - dist) / (field.FillDist - field.BillboardDistance);
            }

            // visible from start_dist - start_dist * fade percentage
            var fadeNear = field.BillboardDistance - (field.BillboardDistance * field.BillboardFadePercentage);

            if (dist >= fadeNear)
            {
                var max = field.BillboardDistance * field.BillboardFadePercentage;
                return (dist - fadeNear) / max;
            }

            // Too close to the camera: invisible
            return 0;
        }
    }
}
