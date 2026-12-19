using GenshinOverlay.Core.Config;
using GenshinOverlay.Core.Macros;

namespace GenshinOverlay.App.Services;

internal sealed class MacroSessionController : IDisposable
{
    private readonly GlobalKeyboardHookService _hook;
    private readonly MacroEngine _engine;

    private bool _isGameFocused;
    private bool _isFlyoutOpen;

    public event Action<IReadOnlyCollection<string>>? RunningMacrosChanged
    {
        add => _engine.RunningMacrosChanged += value;
        remove => _engine.RunningMacrosChanged -= value;
    }

    public MacroSessionController(GlobalKeyboardHookService sharedHook)
    {
        _hook = sharedHook ?? throw new ArgumentNullException(nameof(sharedHook));
        _engine = new MacroEngine(new Win32MacroInputSender());
        _hook.RawKeyEvent += OnRawKeyEvent;
    }

    public void SyncSettings(MacroSettings settings) => _engine.Configure(settings);

    public IReadOnlyCollection<string> GetRunningMacroIds() => _engine.GetRunningMacroIds();

    public void SetGameFocused(bool isFocused)
    {
        _isGameFocused = isFocused;
        UpdateGate();
    }

    public void SetFlyoutOpen(bool isOpen)
    {
        _isFlyoutOpen = isOpen;
        UpdateGate();
    }

    public void StopAll() => _engine.StopAll();

    private void UpdateGate() => _engine.SetGateOpen(_isGameFocused && !_isFlyoutOpen);

    private void OnRawKeyEvent(bool isKeyDown, int vkCode, HotkeyModifiers modifiers, bool isSynthetic)
    {
        // Never allow our own synthesized SendInput events to trigger/toggle macros.
        if (isSynthetic)
        {
            return;
        }

        if (isKeyDown)
        {
            _engine.OnKeyDown(vkCode, modifiers);
        }
        else
        {
            _engine.OnKeyUp(vkCode);
        }
    }

    public void Dispose()
    {
        _hook.RawKeyEvent -= OnRawKeyEvent;
        _engine.Dispose();
    }
}
