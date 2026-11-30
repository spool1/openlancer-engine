// MIT License - Copyright (c) Callum McGing
// This file is subject to the terms and conditions defined in
// LICENSE, which is part of this source code package

using System;
using System.Numerics;
using System.Runtime.CompilerServices;

namespace LibreLancer
{
	public static class AsteroidFieldShared
    {
        public static readonly float DynamicAsteroidMass = 1.5f;

        // The size of the cube array of the renderer: the most cubes of one field that it draws in one frame.
        public const int MaxDrawnCubes = 4000;

        // A cube size below 1 gives no cube grid, because the grid math divides by the cube size as an integer.
        public static bool HasCubeGrid(int cubeSize) => cubeSize >= 1;

        // The place of a cube asteroid relative to the center of its cube. As in retail, the engine clamps each value of
        // the position in the file to -1..1. Then it multiplies the value by half the cube size. So 1 is the face of the
        // cube.
        public static Vector3 CubeOffset(Vector3 position, int cubeSize) =>
            new Vector3(Math.Clamp(position.X, -1f, 1f), Math.Clamp(position.Y, -1f, 1f),
                Math.Clamp(position.Z, -1f, 1f)) * (cubeSize * 0.5f);

        // The cube size of the grid of the asteroid billboards: twice the fill distance, as an integer. A fill distance
        // below 0.5 gives 0, so no grid.
        public static int BillboardCubeSize(float fillDist) => (int) (fillDist * 2);

        // The most grid steps on each side of the center cube that a cube search walks. A search thus walks at most
        // (2 * MaxCubeSteps + 1)^3 cube places, and a very small cube size cannot stop the game. The retail fields
        // need at most 11 steps.
        public const int MaxCubeSteps = 24;

        // The number of grid steps on each side of the center cube that hold a cube within the distance, at most
        // MaxCubeSteps. The cube size must give a cube grid.
        public static int CubeSteps(float distance, int cubeSize) =>
            (int) Math.Min(Math.Floor(distance / cubeSize) + 1, MaxCubeSteps);

        // Gives true when MaxCubeSteps cuts the steps of the distance. A search then does not reach each cube within
        // the distance. The cube size must give a cube grid.
        public static bool CubeStepsAreLimited(float distance, int cubeSize) =>
            Math.Floor(distance / cubeSize) + 1 > MaxCubeSteps;

        // Gives the center of the cube of the grid that holds the point. Gives false when the cube size gives no
        // cube grid. Each caller then skips the cubes of the field.
        public static bool TryGetCloseCube(Vector3 cameraPos, int cubeSize, out Vector3 cube)
        {
            if (!HasCubeGrid(cubeSize))
            {
                cube = default;
                return false;
            }

            var posX = (int) (cameraPos.X < 0 ? cameraPos.X - 0.1f : cameraPos.X + 0.1f);
            var posY = (int) (cameraPos.Y < 0 ? cameraPos.Y - 0.1f : cameraPos.Y + 0.1f);
            var posZ = (int) (cameraPos.Z < 0 ? cameraPos.Z - 0.1f : cameraPos.Z + 0.1f);
            int sz = (int) ((cubeSize + 1.0f) * 0.5f);
            var center = new Vector3(
                posX < 1 ? sz : -sz,
                posY < 1 ? sz : -sz,
                posZ < 1 ? sz : -sz
            );
            var cubePos = new Vector3(
                (posX / cubeSize) * cubeSize,
                (posY / cubeSize) * cubeSize,
                (posZ / cubeSize) * cubeSize
            );
            cube = cubePos + center;
            return true;
        }
		// TODO: This function seems to work, but should probably be analyzed to see if the outputs are any good
		/// <summary>
		/// Function to determine whether or not a cube is present in a field based on fill_rate
		/// </summary>
		/// <returns><c>true</c> if the cube is present, <c>false</c> otherwise.</returns>
		/// <param name="cubePos">Cube position.</param>
		/// <param name="fill_rate">Fill rate.</param>
        public static bool CubeExists(Vector3 cubePos, float emptyFrequency, out int selectedRotation)
		{
			// Check for fill rate
			selectedRotation = 0;
            if (emptyFrequency >= 1)
				return false;
			// integer hash
            var hashValue = PositionHash(cubePos);
            if (hashValue > emptyFrequency)
            {
                var rot = emptyFrequency > float.Epsilon
                    ? (hashValue - emptyFrequency) / (1.0f - emptyFrequency)
                    : hashValue;
                selectedRotation = (int) (rot * 63);
                return true;
            }
            return false;
        }

        public static unsafe float PositionHash(Vector3 cubePos)
        {
            var u = (uint*)&cubePos;
            uint h = hash(u[0]);
            unchecked
            {
                h = (3 * h) + hash(u[1]);
                h = (7 * h) + hash(u[2]);
            }
            // get float
            return constructFloat(h);
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
		// return a float between [0,1] for a hash
        private static unsafe float constructFloat(uint m)
		{
			const uint ieeeMantissa = 0x007FFFFFu;
			const uint ieeeOne = 0x3F800000u;
			m &= ieeeMantissa;
			m |= ieeeOne;
			float f = *(float*)&m;
			return f - 1.0f;
		}
		// simple hash function
        private static uint hash(uint x)
		{
            unchecked
            {
                x += (x << 10);
                x ^= (x >> 6);
                x += (x << 3);
                x ^= (x >> 11);
                x += (x << 15);
                return x;
            }
		}
	}
}

