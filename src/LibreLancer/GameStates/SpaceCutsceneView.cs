// MIT License - Copyright (c) Callum McGing
// This file is subject to the terms and conditions defined in
// LICENSE, which is part of this source code package

using LibreLancer.Thn;

namespace LibreLancer;

/// <summary>
/// The view and the player lock of a mission cutscene in space (OL-0098). Retail gives the view back to the game
/// camera when the script ends. The player lock stays until <c>Act_RevertCam</c>. <see cref="Cutscene.Running"/>
/// stays true after the end, so this part listens for <see cref="Cutscene.ScriptFinished"/>.
/// </summary>
public sealed class SpaceCutsceneView
{
    private Cutscene? cutscene;
    private bool ended;

    /// <summary>The cutscene that plays, or that played last, until <see cref="Stop"/>.</summary>
    public Cutscene? Cutscene => cutscene;

    /// <summary>True while the script runs. The game then shows the view of the script in the letterbox.</summary>
    public bool ShowsScript => cutscene is { Running: true } && !ended;

    /// <summary>The camera of the script while the script runs, else null.</summary>
    public ICamera? ScriptCamera => ShowsScript ? cutscene!.CameraHandle : null;

    /// <summary>True from <see cref="Play"/> until <see cref="Stop"/>. The player cannot fly the ship then.</summary>
    public bool LocksPlayer => cutscene != null;

    /// <summary>Stops the cutscene before it, and starts the script.</summary>
    public void Play(Cutscene next, ThnScript script)
    {
        Stop();
        cutscene = next;
        ended = false;
        next.ScriptFinished += OnEnd;
        next.BeginScene(script);
    }

    /// <summary>Stops the cutscene and frees the player, for <c>Act_RevertCam</c>.</summary>
    public void Stop()
    {
        if (cutscene == null)
        {
            return;
        }

        cutscene.ScriptFinished -= OnEnd;
        cutscene.Dispose();
        cutscene = null;
    }

    private void OnEnd(ThnScript script) => ended = true;
}
