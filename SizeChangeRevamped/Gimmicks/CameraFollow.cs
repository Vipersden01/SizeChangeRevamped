using System;
using Dalamud.Game.ClientState.Conditions;
using Dalamud.Hooking;
using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.Game.Control;
using FFXIVClientStructs.FFXIV.Client.Game.Object;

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
    private const float AimRatio = 0.5085f;
    private float gameAim;
    private float targetAim;
    private float heightScale = 1f;
    private float appliedHeight;

    public CameraFollow(Plugin plugin)
    {
        this.plugin = plugin;
    }

    public void Tick(float scale)
    {
        var configuration = plugin.Configuration;
        if (!configuration.CameraFollow || scale <= Epsilon)
        {
            Restore();
            return;
        }

        var camera = MainCamera();
        if (camera == null)
            return;
        if (Paused(camera))
        {
            lastScale = scale;
            heightScale = 0f;
            return;
        }

        if (!active)
        {
            baseMin = camera->MinDistance;
            baseMax = camera->MaxDistance;
            lastScale = scale;
            active = true;
        }
        else if (MathF.Abs(camera->MaxDistance - writtenMax) > Epsilon || MathF.Abs(camera->MinDistance - writtenMin) > Epsilon)
        {
            baseMin = camera->MinDistance / MinFactor(lastScale, configuration);
            baseMax = camera->MaxDistance / MaxFactor(lastScale, configuration);
        }

        writtenMin = baseMin * MinFactor(scale, configuration);
        writtenMax = baseMax * MaxFactor(scale, configuration);
        camera->MinDistance = writtenMin;
        camera->MaxDistance = writtenMax;

        if (MathF.Abs(scale - lastScale) > Epsilon && lastScale > Epsilon)
        {
            var ratio = scale / lastScale;
            camera->Distance = Math.Clamp(camera->Distance * ratio, writtenMin, writtenMax);
            camera->InterpDistance = Math.Clamp(camera->InterpDistance * ratio, writtenMin, writtenMax);
        }
        lastScale = scale;

        heightScale = configuration.CameraScaleHeight ? scale : 1f;
        EnsureHook(camera);
    }

    public void Restore()
    {
        heightScale = 0f;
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

    internal bool TryDiagnostics(out float game, out float target, out float shift)
    {
        game = gameAim;
        target = targetAim;
        shift = appliedHeight;
        return active;
    }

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
        if (main && appliedHeight != 0f)
            Shift(camera, -appliedHeight);
        updateHook!.Original(camera);
        if (!main)
            return;
        appliedHeight = 0f;
        gameAim = 0f;
        targetAim = 0f;
        try
        {
            if (!active || heightScale <= Epsilon || !plugin.TryLocalBodyHeight(out var actorAddress, out var baseHeight))
                return;
            var actor = (GameObject*)actorAddress;
            gameAim = camera->CameraBase.SceneCamera.LookAtVector.Y - actor->Position.Y;
            targetAim = baseHeight * AimRatio * lastScale + plugin.Configuration.CameraHeightOffset * heightScale;
            var shift = targetAim - gameAim;
            if (float.IsNaN(shift) || float.IsInfinity(shift) || MathF.Abs(shift) <= Epsilon)
                return;
            Shift(camera, shift);
            appliedHeight = shift;
        }
        catch (Exception ex)
        {
            Plugin.Logger.Debug(ex, "Camera height offset skipped");
        }
    }

    private static void Shift(Camera* camera, float y)
    {
        camera->CameraBase.SceneCamera.Object.Position.Y += y;
        camera->CameraBase.SceneCamera.LookAtVector.Y += y;
    }
}
