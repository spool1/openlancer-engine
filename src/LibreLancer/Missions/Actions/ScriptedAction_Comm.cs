// MIT License - Copyright (c) Callum McGing
// This file is subject to the terms and conditions defined in
// LICENSE, which is part of this source code package

using System;
using System.Collections.Generic;
using System.Linq;
using LibreLancer.Data;
using LibreLancer.Data.GameData;
using LibreLancer.Data.Ini;
using LibreLancer.Data.Schema.Missions;
using LibreLancer.Net.Protocol;

namespace LibreLancer.Missions.Actions
{
    public class Act_StartDialog : ScriptedAction
    {
        public string Dialog = string.Empty;

        public Act_StartDialog()
        {
        }
        public Act_StartDialog(MissionAction act) : base(act)
        {
            GetString(nameof(Dialog), 0,  out Dialog, act.Entry);
        }

        public override void Write(IniBuilder.IniSectionBuilder section)
        {
            section.Entry("Act_StartDialog", Dialog);
        }

        public override void Invoke(MissionRuntime runtime, MissionScript script)
        {
            var dlg = script.Dialogs[Dialog];
            var netdlg = new NetDlgLine[dlg.Lines.Count];
            for (int i = 0; i < dlg.Lines.Count; i++)
            {
                var d = dlg.Lines[i];
                var voice = Act_SendComm.GetCommVoice(script, d.Source!, out var fallback);
                var hash = FLHash.CreateID(d.Line!);
                runtime.EnqueueLine(hash, d.Line!);
                netdlg[i] = new NetDlgLine() {
                    TargetIsPlayer = d.Target!.Equals("Player", StringComparison.OrdinalIgnoreCase),
                    Voice = voice,
                    VoiceIsFallback = fallback,
                    Hash = hash
                };
            }

            Act_SendComm.SendLines(runtime, () =>
            {
                for (int i = 0; i < netdlg.Length; i++)
                {
                    var source = dlg.Lines[i].Source!;
                    netdlg[i].Source = Act_SendComm.IsPlayer(source) ? 0 : Act_SendComm.SourceId(runtime, source);
                }
                return netdlg;
            });
        }
    }

    public class Act_SendComm : ScriptedAction
    {
        public string Source = string.Empty;
        public string Destination = string.Empty;
        public string Line = string.Empty;
        // The optional values 3 to 8 (OL-0091). Null when the line does not have the value. The delay, the name text,
        // the body and the accessories have no effect in the engine. The engine keeps them for Write.
        public int? Delay;
        public string? Voice;
        public int? IdsName;
        public string? Head;
        public string? Body;
        public List<string> Accessories = [];

        private const string NoHead = "NO_HEAD";

        public Act_SendComm()
        {
        }
        public Act_SendComm(MissionAction act) : base(act)
        {
            GetString(nameof(Source), 0, out Source, act.Entry);
            GetString(nameof(Destination), 1, out Destination, act.Entry);
            GetString(nameof(Line),  2, out Line, act.Entry);
            var e = act.Entry;
            Delay = e.Count > 3 ? e[3].ToInt32() : null;
            Voice = e.Count > 4 ? e[4].ToString() : null;
            IdsName = e.Count > 5 ? e[5].ToInt32() : null;
            Head = e.Count > 6 ? e[6].ToString() : null;
            Body = e.Count > 7 ? e[7].ToString() : null;
            for (var i = 8; i < e.Count; i++)
            {
                Accessories.Add(e[i].ToString());
            }
        }

        public override void Write(IniBuilder.IniSectionBuilder section)
        {
            // Write each value up to the last value of the line, so that the line keeps its form.
            var count = Body != null || Accessories.Count > 0 ? 8
                : Head != null ? 7
                : IdsName != null ? 6
                : Voice != null ? 5
                : Delay != null ? 4
                : 3;
            List<ValueBase> values = [Source, Destination, Line];
            if (count > 3) values.Add(Delay ?? -1);
            if (count > 4) values.Add(Voice ?? string.Empty);
            if (count > 5) values.Add(IdsName ?? 0);
            if (count > 6) values.Add(Head ?? NoHead);
            if (count > 7) values.Add(Body ?? string.Empty);
            values.AddRange(Accessories.Select(a => (ValueBase)a));
            section.Entry("Act_SendComm", values.ToArray());
        }

        public override void Invoke(MissionRuntime runtime, MissionScript script)
        {
            var netdlg = new NetDlgLine[1];
            var voice = VoiceOf(script, name => runtime.Player.Game.GameData.Items.Bodyparts.Get(name), out var fallback);
            var hash = FLHash.CreateID(Line);
            runtime.EnqueueLine(hash, Line);
            netdlg[0] = new NetDlgLine()
            {
                TargetIsPlayer = Destination.Equals("Player", StringComparison.OrdinalIgnoreCase),
                Voice = voice,
                VoiceIsFallback = fallback,
                Hash = hash
            };
            SendLines(runtime, () =>
            {
                netdlg[0].Source = SourceId(runtime, Source);
                return netdlg;
            });
        }

        // Sends comm lines to the client. Retail runs the actions of a trigger in order, and a spawn action makes its
        // ship at once. So a comm line finds a ship that an earlier action of its trigger spawned. The engine queues
        // each spawn as a world action. So in space, the comm actions also queue their send as a world action, and
        // they find the source ship after the spawns (OL-0095). A docked player, or a player before the spawn of a
        // load, has no space world. The lines then go out at once, with no source ship (OL-0071).
        internal static void SendLines(MissionRuntime runtime, Func<NetDlgLine[]> lines)
        {
            if (runtime.Player.Space == null)
            {
                runtime.Player.RpcClient.RunMissionDialog(lines());
                return;
            }

            runtime.Player.MissionWorldAction(() => runtime.Player.RpcClient.RunMissionDialog(lines()));
        }

        // The net ID of the object with the name in the space world of the player, or 0.
        internal static int SourceId(MissionRuntime runtime, string name) =>
            runtime.Player.Space?.World.GameWorld.GetObject(name)?.NetID ?? 0;

        // The voice that the line plays with: its own voice value (see OwnVoice), else the voice of the sender.
        internal string VoiceOf(MissionScript script, Func<string, Bodypart?> findBodypart, out bool fallback)
        {
            fallback = false;
            return OwnVoice(findBodypart) ?? GetCommVoice(script, Source, out fallback);
        }

        // Retail uses the voice value of the line only when the head value names a head of the body parts. NO_HEAD,
        // an unknown head and a body part that is not a head keep the voice of the sender. The engine looks for the
        // body part only when the line has a voice value and a head.
        internal string? OwnVoice(Func<string, Bodypart?> findBodypart) =>
            !string.IsNullOrWhiteSpace(Voice) && !string.IsNullOrWhiteSpace(Head) &&
            !Head.Equals(NoHead, StringComparison.OrdinalIgnoreCase) && findBodypart(Head) is { IsHead: true }
                ? Voice
                : null;

        internal static bool IsPlayer(string source) => source.Equals("Player", StringComparison.OrdinalIgnoreCase);

        // The voice of a comm line of the speaker. The player talks with the player voice, a mission ship with the
        // voice of its NPC and a mission solar with its voice. For another speaker the engine uses trent_voice, and
        // fallback is true, because retail finds a voice that the engine does not find (OL-0090).
        internal static string GetCommVoice(MissionScript script, string source, out bool fallback)
        {
            fallback = false;
            if (IsPlayer(source))
            {
                return "trent_voice";
            }

            if (script.Ships.TryGetValue(source, out var ship) &&
                !string.IsNullOrWhiteSpace(ship.NPC?.Voice))
            {
                return ship.NPC.Voice;
            }

            if (script.Solars.TryGetValue(source, out var solar) &&
                !string.IsNullOrWhiteSpace(solar.Voice))
            {
                return solar.Voice;
            }

            FLLog.Warning("Missions", $"Could not find comm voice for '{source}', using trent_voice");
            fallback = true;
            return "trent_voice";
        }
    }

    public class Act_EtherComm : ScriptedAction
    {
        public string Voice = string.Empty;
        public int IdsName;
        public string Target = string.Empty;
        public string Line = string.Empty;
        // Priority or maybe duration.
        public int Unknown = -1;
        public string Head = string.Empty;
        public string Body = string.Empty;
        public string Accessory = string.Empty;

        public Act_EtherComm()
        {
        }

        public Act_EtherComm(MissionAction act) : base(act)
        {
            GetString(nameof(Voice), 0, out Voice, act.Entry);
            GetInt(nameof(IdsName), 1, out IdsName, act.Entry);
            GetString(nameof(Target), 2, out Target, act.Entry);
            GetString(nameof(Line), 3, out Line, act.Entry);
            GetInt(nameof(Unknown), 4, out Unknown, act.Entry);
            GetString(nameof(Head), 5, out Head, act.Entry);
            if (Head.Equals("no_head", StringComparison.OrdinalIgnoreCase))
            {
                Head = string.Empty;
            }
            GetString(nameof(Body), 6, out Body, act.Entry);
            if (act.Entry.Count > 7)
            {
                Accessory =  act.Entry[7].ToString();
            }
        }

        public override void Write(IniBuilder.IniSectionBuilder section)
        {
            List<ValueBase> values =
                [Voice, IdsName, Target, Line, Unknown, string.IsNullOrWhiteSpace(Head) ? "no_head" : Head, Body];
            if(!string.IsNullOrWhiteSpace(Accessory))
                values.Add(Accessory);
            section.Entry("Act_EtherComm", values.ToArray());
        }

        public override void Invoke(MissionRuntime runtime, MissionScript script)
        {
            var hash = FLHash.CreateID(Line);
            runtime.EnqueueLine(hash, Line);
            // The same send as the other comm actions, so that the lines of a trigger reach the client in order.
            Act_SendComm.SendLines(runtime, () => [
                new NetDlgLine()
            {
                Source = 0,
                TargetIsPlayer = true,
                Voice = Voice,
                Hash = hash
            }
            ]);
        }
    }
}
