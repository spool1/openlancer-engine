// MIT License - Copyright (c) Callum McGing
// This file is subject to the terms and conditions defined in
// LICENSE, which is part of this source code package

namespace LibreLancer.Render;

// The room rule of the draw lists that the renderer fills again in each frame. Each list has a fixed size.
internal static class DrawListRoom
{
    // Gives true when a list with count of its max entries can take one more entry. Gives false when the list is full.
    // The first time that the list is full, it also logs the text. The warned flag of the list keeps that state.
    public static bool HasRoom(int count, int max, ref int warned, string text)
    {
        if (count < max)
        {
            return true;
        }

        if (LogOnce.FirstTime(ref warned, 1))
        {
            FLLog.Warning("Render", text);
        }

        return false;
    }
}
