using System;
using System.Collections.Generic;
using Panda3D.Core;

namespace Panda3D.Framework.Input;

/// <summary>
/// Owns the contexts and evaluates them each frame: sample the devices, resolve every enabled
/// action, raise events. Higher-priority contexts claim their buttons first, so a contested control
/// only reaches the highest-priority context that binds it.
/// </summary>
internal sealed class InputRuntime
{
    readonly List<InputContext> _contexts = new();
    IInputSampler? _sampler;

    // Reused across frames rather than reallocated in Evaluate (which runs every frame): the original
    // built a HashSet plus a LINQ Where/OrderByDescending and per-context/per-action iterators each time.
    readonly HashSet<ButtonId> _claimed = new();
    readonly List<InputContext> _ordered = new();
    static readonly Comparison<InputContext> ByPriority = (a, b) => b.Priority.CompareTo(a.Priority);

    /// <summary>Set the device sampler.</summary>
    public void SetSampler(IInputSampler sampler)
    {
        _sampler = sampler;
        _claimedSampler = null;
    }

    ClaimedSampler? _claimedSampler;

    public InputContext AddContext(string name, int priority)
    {
        var context = new InputContext(this, name, priority);
        _contexts.Add(context);
        return context;
    }

    public void RemoveContext(InputContext context) => _contexts.Remove(context);

    /// <summary>Sample devices and resolve all actions. Called from the <c>dataLoop</c> each frame.</summary>
    public void Evaluate(float dt)
    {
        if (_sampler is null) return;

        // Once a frame, before any binding asks for a device.
        if (_sampler is DeviceSampler sampler) sampler.BeginFrame();

        _claimed.Clear();
        _ordered.Clear();
        for (int i = 0; i < _contexts.Count; i++)
            if (_contexts[i].Enabled) _ordered.Add(_contexts[i]);

        // Sort in place with a cached comparison. List.Sort is unstable unlike OrderByDescending, but that
        // only reorders equal-priority contexts, which have no defined order relative to each other anyway.
        _ordered.Sort(ByPriority);

        // One sampler for the whole frame rather than one per context: it reads the same claimed set,
        // which is filled as the loop goes.
        IInputSampler scoped = _claimedSampler ??= new ClaimedSampler(_sampler, _claimed);

        for (int c = 0; c < _ordered.Count; c++)
        {
            InputContext context = _ordered[c];
            IReadOnlyList<InputAction> actions = context.Actions;
            for (int a = 0; a < actions.Count; a++)
            {
                InputAction action = actions[a];
                if (action.Enabled) action.Evaluate(_claimed.Count == 0 ? _sampler : scoped, dt);
            }

            context.CollectButtons(_claimed);
        }
    }
}

/// <summary>A sampler that hides buttons already claimed by a higher-priority context.</summary>
internal sealed class ClaimedSampler : IInputSampler
{
    readonly IInputSampler _inner;
    readonly HashSet<ButtonId> _claimed;

    public ClaimedSampler(IInputSampler inner, HashSet<ButtonId> claimed)
    {
        _inner = inner;
        _claimed = claimed;
    }

    public bool IsDown(ButtonId button) => !_claimed.Contains(button) && _inner.IsDown(button);

    // analog axes aren't claimed; contention is button-oriented
    public float Axis(InputDeviceAxis axis) => _inner.Axis(axis);
}
