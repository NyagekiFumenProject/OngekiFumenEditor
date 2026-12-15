using System.ComponentModel;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows.Input;

internal sealed class ThreadKeyboardState : IDisposable
{
    private readonly byte[] original = new byte[256];
    private readonly byte[] current = new byte[256];
    private readonly Dictionary<Key, KeyStates>? originalPortableStates;
    private readonly Dictionary<Key, KeyStates>? portableStates;

    public ThreadKeyboardState()
    {
        if (!GetKeyboardState(original))
            throw new Win32Exception(Marshal.GetLastWin32Error());
        if (Keyboard.PrimaryDevice is { } device && device.GetType().Name == "PortableKeyboardDevice")
            portableStates = device.GetType().GetField("_keyStates", BindingFlags.Instance | BindingFlags.NonPublic)?.GetValue(device) as Dictionary<Key, KeyStates>;
        if (portableStates is not null)
            originalPortableStates = new Dictionary<Key, KeyStates>(portableStates);
        SetModifiers(ModifierKeys.None);
    }

    public void SetModifiers(ModifierKeys modifiers)
    {
        Array.Clear(current);
        if ((modifiers & ModifierKeys.Alt) != 0)
            current[0x12] = current[0xA4] = 0x80;
        if ((modifiers & ModifierKeys.Control) != 0)
            current[0x11] = current[0xA2] = 0x80;
        if ((modifiers & ModifierKeys.Shift) != 0)
            current[0x10] = current[0xA0] = 0x80;
        if ((modifiers & ModifierKeys.Windows) != 0)
            current[0x5B] = 0x80;
        if (!SetKeyboardState(current))
            throw new Win32Exception(Marshal.GetLastWin32Error());

        if (portableStates is not null)
        {
            SetPortableKey(portableStates, Key.LeftAlt, (modifiers & ModifierKeys.Alt) != 0);
            SetPortableKey(portableStates, Key.RightAlt, (modifiers & ModifierKeys.Alt) != 0);
            SetPortableKey(portableStates, Key.LeftCtrl, (modifiers & ModifierKeys.Control) != 0);
            SetPortableKey(portableStates, Key.RightCtrl, (modifiers & ModifierKeys.Control) != 0);
            SetPortableKey(portableStates, Key.LeftShift, (modifiers & ModifierKeys.Shift) != 0);
            SetPortableKey(portableStates, Key.RightShift, (modifiers & ModifierKeys.Shift) != 0);
            SetPortableKey(portableStates, Key.LWin, (modifiers & ModifierKeys.Windows) != 0);
            SetPortableKey(portableStates, Key.RWin, (modifiers & ModifierKeys.Windows) != 0);
        }
    }

    private static void SetPortableKey(Dictionary<Key, KeyStates> states, Key key, bool down)
    {
        if (down)
            states[key] = KeyStates.Down;
        else
            states.Remove(key);
    }

    public void Dispose()
    {
        if (portableStates is not null && originalPortableStates is not null)
        {
            portableStates.Clear();
            foreach (var pair in originalPortableStates)
                portableStates[pair.Key] = pair.Value;
        }
        if (!SetKeyboardState(original))
            throw new Win32Exception(Marshal.GetLastWin32Error());
    }

    // These APIs only change this test thread's key-state table; they send no input
    // and do not activate a window or change the user's foreground input stream.
    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetKeyboardState([Out] byte[] state);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetKeyboardState(byte[] state);
}
