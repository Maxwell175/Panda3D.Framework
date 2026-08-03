using System;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using Panda3D.Core;

namespace Panda3D.Framework.Scheduling;

/// <summary>
/// Registration for the clock (pacing + ticking) and the gameplay scheduler.
/// </summary>
public static class SchedulingServiceCollectionExtensions
{
    /// <summary>
    /// Registers <see cref="IGameClock"/> and the clock configuration (pacing + tick source). See
    /// <see cref="ClockOptions"/>: keep <c>TickClock</c> on for headless, off when <c>RenderFrame</c> ticks.
    /// </summary>
    public static IServiceCollection AddClock(this IServiceCollection services, Action<ClockOptions>? configure = null)
    {
        if (configure is not null) services.Configure(configure);
        services.TryAddSingleton<IGameClock, GameClock>();
        services.TryAddEnumerable(
            ServiceDescriptor.Singleton<IHostedService, ClockConfigurator>());
        return services;
    }

    /// <summary>Registers <see cref="IFrameScheduler"/> (and a clock for it to read).</summary>
    public static IServiceCollection AddScheduler(this IServiceCollection services)
    {
        services.TryAddSingleton<IGameClock, GameClock>();
        services.TryAddSingleton<IFrameScheduler, FrameScheduler>();
        return services;
    }

    /// <summary>
    /// Sweeps Panda's interned <c>TransformState</c> and <c>RenderState</c> tables once a frame, as
    /// <c>ShowBase</c>'s <c>garbageCollectStates</c> task does. <c>AddRendering</c> calls this, so a
    /// windowed app gets it free; a headless host that mutates a scene graph must call it itself.
    /// </summary>
    /// <remarks>
    /// <para>Panda interns transforms and render states so equality is a pointer compare; an entry
    /// whose last reference is gone stays in the table at a zero count until
    /// <see cref="TransformState.GarbageCollect"/> runs. Nothing in the engine calls it —
    /// <c>render_frame</c> does not — so an app that composes its own frame loop leaks for the life of
    /// the process. It is invisible to a managed profiler: resident memory climbs while
    /// <c>GC.GetTotalMemory</c> stays flat, because none of it is on the .NET heap.</para>
    /// <para>Idempotent: the task is registered by name, so calling this and <c>AddRendering</c> leaves one.</para>
    /// </remarks>
    public static IServiceCollection AddStateGarbageCollection(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        // When garbage-collect-states is off, TransformState/RenderState.GarbageCollect() are no-ops
        // (the application has taken ownership of the tables), so don't register a task that can't act.
        if (!new ConfigVariableBool("garbage-collect-states", true).GetValue()) return services;

        return services.AddFrameTask("garbageCollectStates", FrameSlots.StateCollection, _ =>
        {
            TransformState.GarbageCollect();
            RenderState.GarbageCollect();
            return TaskResult.Continue;
        });
    }
}

/// <summary>Applies clock pacing and the ticking-chain choice at host start.</summary>
internal sealed class ClockConfigurator : IHostedService
{
    readonly ClockOptions _options;
    readonly IServiceProvider _provider;

    public ClockConfigurator(IOptions<ClockOptions> options, IServiceProvider provider)
    {
        _options = options.Value;
        _provider = provider;
    }

    public Task StartAsync(CancellationToken cancellationToken)
    {
        var clock = ClockObject.GetGlobalClock();

        if (_options.LimitFrameRate)
        {
            clock.SetMode(ClockObjectMode.MLimited);
            clock.SetFrameRate(_options.MaxFps);
        }
        if (_options.MaxDt > 0)
            clock.SetMaxDt(_options.MaxDt);

        // tick from the default chain only when nothing else does — RenderFrame registers an
        // IClockTickSource, headless registers none; avoids a double-advance
        if (_options.TickClock && _provider.GetService(typeof(IClockTickSource)) is null)
        {
            var chain = AsyncTaskManager.GetGlobalPtr().FindTaskChain("default");
            chain?.SetTickClock(true);
        }

        return Task.CompletedTask;
    }

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}
