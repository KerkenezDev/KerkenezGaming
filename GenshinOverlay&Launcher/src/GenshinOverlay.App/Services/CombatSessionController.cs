using System.Diagnostics;
using GenshinOverlay.Core.Combat;
using GenshinOverlay.Core.Config;
using GenshinOverlay.Core.Models;

namespace GenshinOverlay.App.Services;

internal sealed class CombatSessionController : IDisposable
{
    private readonly Lock _sync = new();
    private readonly Stopwatch _clock = Stopwatch.StartNew();
    private readonly CombatTimerEngine _engine = new();
    private readonly GlobalKeyboardHookService _hook;

    private bool _isGameFocused;
    private bool _isFlyoutOpen;

    public bool IsHookInstalled => _hook.IsInstalled;
    public bool IsHookActive => _hook.IsInstalled && _hook.IsEnabled;

    public CombatSessionController(GlobalKeyboardHookService sharedHook)
    {
        _hook = sharedHook ?? throw new ArgumentNullException(nameof(sharedHook));
        _hook.KeyEvent += OnKeyEvent;
    }

    public void SyncTeamAndKeybinds(AppConfig config)
    {
        ArgumentNullException.ThrowIfNull(config);
        var roster = new RosterManager(config);
        var activeTeam = roster.GetActiveTeam();
        IReadOnlyDictionary<PartySlotIndex, CharacterProfile?> slots = activeTeam is null
            ? new Dictionary<PartySlotIndex, CharacterProfile?>()
            : roster.ResolveSlots(activeTeam);

        lock (_sync)
        {
            _engine.UpdateKeybinds(config.CombatKeybinds);
            _engine.ConfigureTeam(slots);
        }
    }

    public void SetGameFocused(bool isFocused)
    {
        if (_isGameFocused == isFocused)
        {
            return;
        }

        _isGameFocused = isFocused;
        ClearIfClosed();
    }

    public void SetFlyoutOpen(bool isOpen)
    {
        if (_isFlyoutOpen == isOpen)
        {
            return;
        }

        _isFlyoutOpen = isOpen;
        ClearIfClosed();
    }

    public void ResetTimers()
    {
        lock (_sync)
        {
            _engine.ResetAllTimers();
        }
    }

    public void SyncDetectedActiveSlot(PartySlotIndex? detectedSlot)
    {
        if (detectedSlot is null)
        {
            return;
        }

        lock (_sync)
        {
            _engine.SyncDetectedActiveSlot(detectedSlot);
        }
    }

    public CombatEngineSnapshot GetCurrentSnapshot()
    {
        var now = _clock.Elapsed;
        lock (_sync)
        {
            return _engine.GetSnapshot(now);
        }
    }

    private void ClearIfClosed()
    {
        if (!_isGameFocused || _isFlyoutOpen)
        {
            lock (_sync)
            {
                _engine.ClearHeldKeys();
            }
        }
    }

    private void OnKeyEvent(bool isKeyDown, int vkCode, bool altDown)
    {
        var now = _clock.Elapsed;
        lock (_sync)
        {
            if (isKeyDown)
            {
                _engine.OnKeyDown(vkCode, altDown, now);
            }
            else
            {
                _engine.OnKeyUp(vkCode, now);
            }
        }
    }

    public void Dispose()
    {
        _hook.KeyEvent -= OnKeyEvent;
    }
}
