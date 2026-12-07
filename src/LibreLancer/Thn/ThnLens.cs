// MIT License - Copyright (c) Callum McGing
// This file is subject to the terms and conditions defined in
// LICENSE, which is part of this source code package

namespace LibreLancer.Thn;

/// <summary>
/// The lens of a THN camera: half the horizontal angle for a 4:3 screen in degrees, and the near and far planes.
/// </summary>
public readonly record struct ThnLens(float FovH, float Znear, float Zfar)
{
    /// <summary>
    /// The lens of the space camera of the game (OL-0099). The <c>[ChaseCamera]</c> of <c>Cameras.ini</c> has
    /// <c>fovx = 70</c>, which is a THN <c>fovh</c> of 35. The planes are 3 and 250,000. Retail takes only the pose of a
    /// THN camera in space, so a mission cutscene in space shows its view through this lens.
    /// </summary>
    public static ThnLens Space { get; } = new(35, 3, 250_000);
}
