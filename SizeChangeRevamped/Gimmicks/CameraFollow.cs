using System;
using Dalamud.Game.ClientState.Conditions;
using Dalamud.Hooking;
using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.Game.Control;
using FFXIVClientStructs.FFXIV.Client.Game.Character;
using FFXIVClientStructs.FFXIV.Client.Game.Object;
using CharacterBase = FFXIVClientStructs.FFXIV.Client.Graphics.Scene.CharacterBase;

namespace SizeChange.Gimmicks;

internal unsafe delegate void CameraUpdate(Camera* camera);

internal sealed unsafe class CameraFollow : IDisposable
{
    private const float Epsilon = 0.0001f;
    private readonly Plugin plugin;
    private Hook<CameraUpdate>? updateHook;
    private bool hookFailed;
    private bool active;
    private float baseMin;
    private float baseMax;
    private float writtenMin;
    private float writtenMax;
    private float lastScale = 1f;
    private float lastZoomScale = 1f;
    private const float AimRatio = 0.77f;
    private const long HeadRetryMs = 100;
    private nint headDraw;
    private float headRest;
    private float headCandidate;
    private bool headReady;
    private long headRetryAt;
    private const float PoseSmoothSeconds = 0.15f;
    private const float TiltSmoothSeconds = 0.5f;
    private const float TiltLimit = 0.5f;
    private bool pivotApplied;
    private float gameAim;
    private float targetAim;
    private float heightScale = 1f;
    private float pose = 1f;
    private long poseAt;
    private float tiltExtra;
    private bool tiltReady;
    private long tiltAt;
    private float tiltScale;
    private float tiltPose;
    private float tiltFeet;

    public CameraFollow(Plugin plugin)
    {
        this.plugin = plugin;
    }

    public void Tick(float scale, float poseFactor)
    {
        var configuration = plugin.Configuration;
        if (!configuration.CameraFollow || scale <= Epsilon)
        {
            Restore();
            return;
        }

        if (float.IsNaN(poseFactor) || poseFactor <= Epsilon)
            poseFactor = 1f;
        var camera = MainCamera();
        if (camera == null)
            return;
        if (Paused(camera) && !ModelMissing())
        {
            lastScale = scale;
            lastZoomScale = scale;
            heightScale = 0f;
            pose = poseFactor;
            poseAt = 0;
            ReleasePivot();
            return;
        }

        var now = Environment.TickCount64;
        if (!active || poseAt == 0)
            pose = poseFactor;
        else
            pose += (poseFactor - pose) * Blend(now - poseAt, PoseSmoothSeconds);
        poseAt = now;

        // Zoom follows the racial edit as well as the plugin size. The aim keeps its own lastScale.
        var zoomScale = scale * LocalEdit();
        if (!active)
        {
            baseMin = camera->MinDistance;
            baseMax = camera->MaxDistance;
            lastScale = scale;
            lastZoomScale = zoomScale;
            active = true;
        }
        else if (MathF.Abs(camera->MaxDistance - writtenMax) > Epsilon || MathF.Abs(camera->MinDistance - writtenMin) > Epsilon)
        {
            baseMin = camera->MinDistance / MinFactor(lastZoomScale, configuration);
            baseMax = camera->MaxDistance / MaxFactor(lastZoomScale, configuration);
        }

        writtenMin = baseMin * MinFactor(zoomScale, configuration);
        writtenMax = baseMax * MaxFactor(zoomScale, configuration);
        camera->MinDistance = writtenMin;
        camera->MaxDistance = writtenMax;

        if (MathF.Abs(zoomScale - lastZoomScale) > Epsilon && lastZoomScale > Epsilon)
        {
            var ratio = zoomScale / lastZoomScale;
            camera->Distance = Math.Clamp(camera->Distance * ratio, writtenMin, writtenMax);
            camera->InterpDistance = Math.Clamp(camera->InterpDistance * ratio, writtenMin, writtenMax);
        }
        lastScale = scale;
        lastZoomScale = zoomScale;

        heightScale = configuration.CameraScaleHeight ? zoomScale : 1f;
        EnsureHook(camera);
        ApplyPivot();
    }

    public void Restore()
    {
        heightScale = 0f;
        poseAt = 0;
        ReleasePivot();
        if (!active)
            return;
        active = false;
        var camera = MainCamera();
        if (camera == null)
            return;
        camera->MinDistance = baseMin;
        camera->MaxDistance = baseMax;
        camera->Distance = Math.Clamp(camera->Distance, baseMin, baseMax);
        camera->InterpDistance = Math.Clamp(camera->InterpDistance, baseMin, baseMax);
    }

    public void Dispose()
    {
        Restore();
        updateHook?.Dispose();
        updateHook = null;
    }

    internal float HeadRest => headRest;

    internal bool TryDiagnostics(out float game, out float target, out float extra)
    {
        game = gameAim;
        target = targetAim;
        extra = tiltExtra;
        return active;
    }

    private static float Blend(long elapsedMs, float seconds)
        => 1f - MathF.Exp(-Math.Clamp(elapsedMs / 1000f, 0f, 0.25f) / seconds);

    private static float MinFactor(float scale, Configuration configuration) => Math.Min(scale, configuration.CameraMaxZoomScale);

    private static float MaxFactor(float scale, Configuration configuration) => Math.Clamp(scale, 1f, configuration.CameraMaxZoomScale);

    private static Camera* MainCamera()
    {
        var manager = CameraManager.Instance();
        return manager == null ? null : manager->Camera;
    }

    private static bool Paused(Camera* camera)
    {
        if (Plugin.ClientState.IsGPosing)
            return true;
        if (Plugin.Condition[ConditionFlag.WatchingCutscene] || Plugin.Condition[ConditionFlag.WatchingCutscene78] || Plugin.Condition[ConditionFlag.OccupiedInCutSceneEvent])
            return true;
        return camera->ControlMode is CameraControlMode.FirstPerson or CameraControlMode.LockonFirstPerson or CameraControlMode.FirstPersonUnk;
    }

    private void EnsureHook(Camera* camera)
    {
        if (updateHook != null || hookFailed)
            return;
        try
        {
            var address = (nint)camera->VirtualTable->Update;
            updateHook = Plugin.GameInterop.HookFromAddress<CameraUpdate>(address, Detour);
            updateHook.Enable();
        }
        catch (Exception ex)
        {
            hookFailed = true;
            updateHook?.Dispose();
            updateHook = null;
            Plugin.Logger.Warning(ex, "Camera height offset is unavailable");
        }
    }

    private void Detour(Camera* camera)
    {
        var main = camera == MainCamera();
        if (main)
            ApplyPivot();
        updateHook!.Original(camera);
        if (!main)
            return;
        gameAim = 0f;
        try
        {
            var player = Plugin.ObjectTable.LocalPlayer;
            if (player == null)
                return;
            var actor = (GameObject*)player.Address;
            gameAim = camera->CameraBase.SceneCamera.LookAtVector.Y - actor->Position.Y;
            MeasureTilt(gameAim - actor->CameraOffset.Y, actor->Position.Y);
        }
        catch (Exception ex)
        {
            Plugin.Logger.Debug(ex, "Camera aim reading skipped");
        }
    }

    // The game aims a fixed distance below the pivot. Sample it only while size and footing are steady,
    // so the camera's own catch-up lag is not mistaken for it.
    private void MeasureTilt(float extra, float feet)
    {
        var now = Environment.TickCount64;
        var steady = MathF.Abs(lastScale - tiltScale) <= Epsilon && MathF.Abs(pose - tiltPose) <= 0.001f && MathF.Abs(feet - tiltFeet) <= 0.001f;
        tiltScale = lastScale;
        tiltPose = pose;
        tiltFeet = feet;
        if (!pivotApplied || heightScale <= Epsilon)
        {
            tiltAt = 0;
            return;
        }
        if (!steady || float.IsNaN(extra) || float.IsInfinity(extra))
        {
            tiltAt = now;
            return;
        }
        extra = Math.Clamp(extra, -TiltLimit, 0f);
        if (!tiltReady)
            tiltExtra = extra;
        else if (tiltAt != 0)
            tiltExtra += (extra - tiltExtra) * Blend(now - tiltAt, TiltSmoothSeconds);
        tiltReady = true;
        tiltAt = now;
    }

    // The game's camera pivots on feet + GameObject.CameraOffset, then runs its own ground and wall checks.
    private void ApplyPivot()
    {
        if (!active || heightScale <= Epsilon)
            return;
        try
        {
            var player = Plugin.ObjectTable.LocalPlayer;
            if (player == null)
                return;
            var actor = (GameObject*)player.Address;
            var draw = (CharacterBase*)actor->DrawObject;
            var head = HeadRestHeight(draw);
            if (head <= Epsilon)
                return;
            var aim = head * RacialScale.Read(draw) * AimRatio * pose * lastScale + plugin.Configuration.CameraHeightOffset * heightScale;
            if (float.IsNaN(aim) || float.IsInfinity(aim))
                return;
            if (!pivotApplied)
                plugin.NoteScaleEvent("Camera pivot was " + actor->CameraOffsetTarget.Y.ToString("0.###") + " at object scale " + actor->Scale.ToString("0.###"));
            // Below size 1 the game's fixed downward shift would swallow the whole character, so shrink it with the size.
            var pivot = lastScale < 1f ? aim + tiltExtra * (lastScale - 1f) : aim;
            actor->CameraOffset.Y = pivot;
            actor->CameraOffsetTarget.Y = pivot;
            targetAim = aim;
            pivotApplied = true;
        }
        catch (Exception ex)
        {
            Plugin.Logger.Debug(ex, "Camera pivot skipped");
        }
    }

    private void ReleasePivot()
    {
        if (!pivotApplied)
            return;
        pivotApplied = false;
        targetAim = 0f;
        try
        {
            var player = Plugin.ObjectTable.LocalPlayer;
            if (player == null || headRest <= Epsilon)
                return;
            var actor = (GameObject*)player.Address;
            var scale = lastScale > Epsilon ? lastScale : (actor->Scale > Epsilon ? actor->Scale : 1f);
            var aim = headRest * RacialScale.Read((CharacterBase*)actor->DrawObject) * AimRatio * pose * scale;
            actor->CameraOffset.Y = aim;
            actor->CameraOffsetTarget.Y = aim;
        }
        catch (Exception ex)
        {
            Plugin.Logger.Debug(ex, "Camera pivot release skipped");
        }
    }

    private static bool ModelMissing()
    {
        var player = Plugin.ObjectTable.LocalPlayer;
        if (player == null)
            return true;
        var actor = (GameObject*)player.Address;
        return actor->DrawObject == null;
    }

    private static float LocalEdit()
    {
        var player = Plugin.ObjectTable.LocalPlayer;
        if (player == null)
            return 1f;
        var actor = (Character*)player.Address;
        return RacialScale.Edit(actor, (CharacterBase*)actor->DrawObject);
    }

    private float HeadRestHeight(CharacterBase* draw)
    {
        if (draw == null)
            return headRest;
        var pointer = (nint)draw;
        if (pointer != headDraw)
        {
            headDraw = pointer;
            headCandidate = 0;
            headReady = false;
            headRetryAt = 0;
        }
        if (headReady)
            return headRest;
        var now = Environment.TickCount64;
        if (now < headRetryAt)
            return headRest;
        headRetryAt = now + HeadRetryMs;
        var read = HeadBone.ReadRest(draw);
        if (read <= Epsilon)
            return headRest;
        if (headCandidate > Epsilon && MathF.Abs(read - headCandidate) <= 0.01f)
        {
            headRest = read;
            headReady = true;
            return headRest;
        }
        headCandidate = read;
        return headRest;
    }
}
