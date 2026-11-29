// MIT License - Copyright (c) Callum McGing
// This file is subject to the terms and conditions defined in
// LICENSE, which is part of this source code package

using System.Threading;

namespace LibreLancer;

// The flags of the warnings that an object logs one time only.
internal static class LogOnce
{
    // Sets the flag of a warning in the flags. Gives true only the first time, so that the caller logs the warning one
    // time. Threads can share the flags.
    public static bool FirstTime(ref int flags, int flag) => (Interlocked.Or(ref flags, flag) & flag) == 0;
}
