using System;
using Dalamud.Plugin;
using Dalamud.Plugin.Ipc;

namespace SkinStudio.Ipc;

public sealed class GlamourerIpc : IDisposable
{
    private const string StateChangedWithTypeLabel = "Penumbra.StateChangedWithType";

    private readonly ICallGateSubscriber<nint, int, object> stateChanged;

    public event Action<nint>? AppearanceChanged;

    public GlamourerIpc(IDalamudPluginInterface pi)
    {
        stateChanged = pi.GetIpcSubscriber<nint, int, object>(StateChangedWithTypeLabel);
        stateChanged.Subscribe(OnStateChanged);
    }

    public void Dispose() => stateChanged.Unsubscribe(OnStateChanged);

    private void OnStateChanged(nint actor, int type)
    {
        if (type is 0 or 1 or 2 or 7 or 9 or 10)
            AppearanceChanged?.Invoke(actor);
    }
}
