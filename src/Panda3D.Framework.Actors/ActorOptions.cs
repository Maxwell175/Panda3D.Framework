using Panda3D.Core;

namespace Panda3D.Framework.Actors;

/// <summary>Per-load actor options.</summary>
public sealed class ActorOptions
{
    /// <summary>
    /// Interpolate between animation frames. Defaults to Panda's <c>interpolate-frames</c> config: loaders
    /// call <c>PartBundle.SetFrameBlendFlag</c> on every part unconditionally, so a hard-coded
    /// <see langword="false"/> would override what a .prc enabled. Read per instance, not cached in a
    /// static, since .prc data can load late; an explicit assignment still wins either way.
    /// </summary>
    public bool FrameBlend { get; set; } = new ConfigVariableBool("interpolate-frames", false).GetValue();

    /// <summary>Keep a loose part hierarchy rather than flattening.</summary>
    public bool LooseHierarchy { get; set; }
}
