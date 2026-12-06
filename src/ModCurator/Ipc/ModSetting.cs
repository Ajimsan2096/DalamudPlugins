using System.Collections.Generic;
using Dalamud.Plugin;
using Dalamud.Plugin.Ipc;

namespace ModCurator.Ipc;

/// <summary>Effective settings of one mod in one collection, as Penumbra reports them.</summary>
public sealed record ModSetting(bool Enabled, int Priority, Dictionary<string, List<string>> Options, bool Inherited);
