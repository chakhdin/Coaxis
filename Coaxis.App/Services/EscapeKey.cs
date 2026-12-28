// Coaxis.App/Services/EscapeKey.cs
// Purpose:
//   Hears the Esc key whatever has the focus, so that it always stops the mount.
// Copyright (c) 2026 chakhdin
// SPDX-License-Identifier: MIT

using System.Runtime.InteropServices;

namespace Coaxis.App.Services;

/// <summary>
/// Tells when Esc goes down anywhere in the app. Dialogs, open lists and menus stand outside the page, so the page does not
/// get their keys; a keyboard hook on the UI thread sees them all. The key still does what it usually does.
/// </summary>
internal sealed class EscapeKey
{
    /// <summary>Windows' number for a keyboard hook.</summary>
    private const int KeyboardHook = 2;

    /// <summary>Windows' number for the Esc key.</summary>
    private const int Escape = 0x1B;

    /// <summary>Set in the message's second value when the key was down already.</summary>
    private const long WasDown = 1L << 30;

    /// <summary>Set in the message's second value when the key goes up.</summary>
    private const long GoesUp = 1L << 31;

    /// <summary>Called on the UI thread when the key goes down.</summary>
    private readonly Action pressed;

    /// <summary>The hook's procedure; kept here because Windows holds only a pointer to it.</summary>
    private readonly HookProcedure procedure;

    /// <summary>Starts listening, until the process ends. Call on the UI thread, and keep the object as long as the window.</summary>
    /// <param name="pressed">Called when the key goes down; not for the repeats of a held key.</param>
    public EscapeKey(Action pressed)
    {
        this.pressed = pressed;
        procedure = Handle;
        SetWindowsHookEx(KeyboardHook, procedure, IntPtr.Zero, GetCurrentThreadId());
    }

    /// <summary>A procedure that Windows calls for each key message of a thread.</summary>
    /// <param name="code">0 when the message is being taken from the queue.</param>
    /// <param name="wParam">The key.</param>
    /// <param name="lParam">Flags.</param>
    /// <returns>The answer.</returns>
    private delegate IntPtr HookProcedure(int code, IntPtr wParam, IntPtr lParam);

    /// <inheritdoc cref="HookProcedure"/>
    private IntPtr Handle(int code, IntPtr wParam, IntPtr lParam)
    {
        if (code == 0 && (long)wParam == Escape && ((long)lParam & (WasDown | GoesUp)) == 0)
        {
            // Nothing may throw into Windows.
            try { pressed(); }
            catch (Exception e) when (e is not OutOfMemoryException) { }
        }
        return CallNextHookEx(IntPtr.Zero, code, wParam, lParam);
    }

    /// <summary>Puts a procedure before a thread's messages.</summary>
    /// <param name="kind">The kind of hook.</param>
    /// <param name="procedure">The procedure.</param>
    /// <param name="module">Zero for a procedure of this process.</param>
    /// <param name="thread">The thread.</param>
    /// <returns>The hook, or zero when it failed.</returns>
    [DllImport("user32.dll", EntryPoint = "SetWindowsHookExW")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern IntPtr SetWindowsHookEx(int kind, HookProcedure procedure, IntPtr module, uint thread);

    /// <summary>Passes a message on to the other hooks.</summary>
    /// <param name="hook">Ignored by Windows.</param>
    /// <param name="code">The code.</param>
    /// <param name="wParam">The key.</param>
    /// <param name="lParam">Flags.</param>
    /// <returns>The answer.</returns>
    [DllImport("user32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern IntPtr CallNextHookEx(IntPtr hook, int code, IntPtr wParam, IntPtr lParam);

    /// <summary>This thread's number.</summary>
    /// <returns>The number.</returns>
    [DllImport("kernel32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern uint GetCurrentThreadId();
}
