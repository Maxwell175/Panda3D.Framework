using System;
using System.Collections.Generic;
using System.Reactive.Disposables;
using Panda3D.Core;

namespace Panda3D.Framework.Input;

/// <summary>
/// The production sampler: keyboard/mouse from a view's <c>MouseWatcher</c>, plus gamepad buttons and
/// analog axes from the <c>InputDeviceManager</c>. An analog axis value needs a binding release to
/// publish it; composite/keyboard axes (built from buttons) are unaffected.
/// </summary>
internal sealed class DeviceSampler : IInputSampler, IDisposable
{
    readonly Func<IMouseWatcher?> _watcher;
    readonly IDevices _devices;
    readonly IDisposable _hotplug;

    // The connected devices, refreshed once a frame rather than once per binding lookup: enumerating the
    // device manager is a native call returning a fresh wrapper set. Hotplug is picked up next frame.
    readonly List<InputDevice> _connected = new();
    bool _sampled;

    // The button/axis state wrappers each device exposes, looked up once and kept. FindButton/FindAxis
    // allocate a fresh wrapper per call, and were called per binding per device per frame. Keeping them is
    // safe: they are live views (Pressed/Known/Value read through to the device), dropped only when the
    // device list changes — the one time the underlying storage can move.
    readonly List<Dictionary<int, InputDevice.ButtonState?>> _buttons = new();
    readonly List<Dictionary<InputDeviceAxis, InputDevice.AxisState?>> _axes = new();

    public DeviceSampler(Func<IMouseWatcher?> watcher, IDevices devices)
    {
        _watcher = watcher;
        _devices = devices;

        // Invalidate on hotplug rather than polling: the device list only changes on connect/disconnect,
        // and comparing snapshots is futile anyway — each devices[i] is a fresh wrapper around the same
        // native pointer, so no equality test on them means anything.
        _hotplug = new CompositeDisposable(
            devices.Connected.Subscribe(_ => Invalidate()),
            devices.Disconnected.Subscribe(_ => Invalidate()));
    }

    void Invalidate() => _sampled = false;

    public void Dispose() => _hotplug.Dispose();

    /// <summary>Refreshes the device list. Called once per frame, before any binding is evaluated.</summary>
    public void BeginFrame()
    {
        // Nothing to do unless a hotplug invalidated the cache.
        if (_sampled) return;
        Rebuild();
    }

    void Rebuild()
    {
        _connected.Clear();
        _buttons.Clear();
        _axes.Clear();
        foreach (InputDevice device in _devices.All)
        {
            _connected.Add(device);
            _buttons.Add(new Dictionary<int, InputDevice.ButtonState?>());
            _axes.Add(new Dictionary<InputDeviceAxis, InputDevice.AxisState?>());
        }

        _sampled = true;
    }

    public bool IsDown(ButtonId button)
    {
        int handle = button.Handle;
        var watcher = _watcher();
        if (watcher is not null && watcher.IsButtonDown(handle))
            return true;

        // Guarded so a sampler used outside a frame loop — a test, a tool — still sees devices.
        if (!_sampled) Rebuild();
        for (int i = 0; i < _connected.Count; i++)
        {
            Dictionary<int, InputDevice.ButtonState?> known = _buttons[i];
            if (!known.TryGetValue(handle, out InputDevice.ButtonState? state))
                known[handle] = state = _connected[i].FindButton(handle);
            if (state is not null && state.Known && state.Pressed)
                return true;
        }
        return false;
    }

    public float Axis(InputDeviceAxis axis)
    {
        // first device that reports this axis; Known separates a live value from an absent axis
        if (!_sampled) Rebuild();
        for (int i = 0; i < _connected.Count; i++)
        {
            Dictionary<InputDeviceAxis, InputDevice.AxisState?> known = _axes[i];
            if (!known.TryGetValue(axis, out InputDevice.AxisState? state))
                known[axis] = state = _connected[i].FindAxis(axis);
            if (state is not null && state.Known)
                return (float)state.Value;
        }
        return 0f;
    }
}
