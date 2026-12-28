// Coaxis.Core/ComDevice.cs
// Purpose:
//   An ASCOM device through Windows' COM, by its ProgID, and ASCOM's own dialog for choosing one. Holds only what needs
//   Windows; what the app does with a device is elsewhere.
// Copyright (c) 2026 chakhdin
// SPDX-License-Identifier: MIT

using System.Collections;
using System.Globalization;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace Coaxis.Core;

/// <summary>
/// A driver that is a COM object. The object lives on a thread of its own, and every call is made there, because most
/// drivers are written for a single thread that also handles window messages.
/// </summary>
[SupportedOSPlatform("windows")]
public sealed class ComDevice : IAscomDevice
{
    /// <summary>COM's error for a class that is not registered for this kind of process, as with a 32-bit driver.</summary>
    private const int ClassNotRegistered = unchecked((int)0x80040154);

    /// <summary>Errors that mean that the driver's own process has ended or cannot be reached.</summary>
    private static readonly int[] Gone = { unchecked((int)0x800706BA), unchecked((int)0x800706BE), unchecked((int)0x80010108), unchecked((int)0x80010007) };

    /// <summary>The thread the driver lives on.</summary>
    private readonly StaThread thread;

    /// <summary>The driver; used only on <see cref="thread"/>.</summary>
    private readonly object driver;

    /// <summary>Wraps a driver.</summary>
    /// <param name="thread">The thread it was created on.</param>
    /// <param name="driver">The driver.</param>
    private ComDevice(StaThread thread, object driver)
    {
        this.thread = thread;
        this.driver = driver;
    }

    /// <summary>Starts a driver.</summary>
    /// <param name="progId">Its ProgID, such as <c>EQMOD.Telescope</c>.</param>
    /// <param name="cancellationToken">Cancels the wait; the driver is then let go once it has started.</param>
    /// <returns>The driver, not yet connected to its device.</returns>
    /// <exception cref="AscomException">When there is no such driver, or this 64-bit app cannot load it.</exception>
    /// <exception cref="OperationCanceledException">When cancelled.</exception>
    public static async Task<IAscomDevice> OpenAsync(string progId, CancellationToken cancellationToken)
    {
        var thread = new StaThread($"ASCOM {progId}");
        try
        {
            object driver = await thread.RunAsync(() => Create(progId), cancellationToken).ConfigureAwait(false);
            return new ComDevice(thread, driver);
        }
        catch
        {
            thread.Dispose();
            throw;
        }
    }

    /// <summary>Shows ASCOM's Chooser, where the user picks a driver and sets it up.</summary>
    /// <param name="deviceType">The type of device, such as <c>Telescope</c>.</param>
    /// <param name="current">The ProgID chosen before, or null.</param>
    /// <returns>The ProgID chosen, or null when the user cancelled.</returns>
    /// <exception cref="AscomException">When the ASCOM Platform is not installed or its dialog fails.</exception>
    public static async Task<string?> ChooseAsync(string deviceType, string? current)
    {
        using var thread = new StaThread("ASCOM Chooser");
        return await thread.RunAsync(() =>
        {
            if (Type.GetTypeFromProgID("ASCOM.Utilities.Chooser") is null) throw new AscomException(AscomErrorKind.Unreachable, Texts.Get("AscomMissing"));
            object chooser = Create("ASCOM.Utilities.Chooser");
            try
            {
                Invoke(chooser, "DeviceType", BindingFlags.SetProperty, deviceType);
                string? chosen = Invoke(chooser, "Choose", BindingFlags.InvokeMethod, current ?? "") as string;
                return string.IsNullOrEmpty(chosen) ? null : chosen;
            }
            finally { Release(chooser); }
        }, CancellationToken.None).ConfigureAwait(false);
    }

    /// <inheritdoc/>
    public Task<T> GetAsync<T>(string member, CancellationToken cancellationToken, params (string Name, object Value)[] arguments) =>
        thread.RunAsync(() => ConvertTo<T>(Invoke(driver, member, BindingFlags.GetProperty | BindingFlags.InvokeMethod, Values(arguments))), cancellationToken);

    /// <inheritdoc/>
    public Task SetAsync(string property, object value, CancellationToken cancellationToken) =>
        thread.RunAsync(() => Invoke(driver, property, BindingFlags.SetProperty, value), cancellationToken);

    /// <inheritdoc/>
    public Task CallAsync(string method, CancellationToken cancellationToken, params (string Name, object Value)[] arguments) =>
        thread.RunAsync(() => Invoke(driver, method, BindingFlags.InvokeMethod, Values(arguments)), cancellationToken);

    /// <summary>Lets the driver go, after the calls already made, and ends its thread. Does not wait.</summary>
    public void Dispose()
    {
        _ = thread.RunAsync<object?>(() =>
        {
            Release(driver);
            return null;
        }, CancellationToken.None);
        thread.Dispose();
    }

    /// <summary>The values of the parameters; COM goes by their order.</summary>
    /// <param name="arguments">The parameters.</param>
    /// <returns>The values.</returns>
    private static object[] Values((string Name, object Value)[] arguments) => arguments.Select(a => a.Value).ToArray();

    /// <summary>Creates a COM object on the current thread.</summary>
    /// <param name="progId">Its ProgID.</param>
    /// <returns>The object.</returns>
    /// <exception cref="AscomException">When that fails.</exception>
    private static object Create(string progId)
    {
        Type type = Type.GetTypeFromProgID(progId) ?? throw new AscomException(AscomErrorKind.Unreachable, Texts.Format("AscomNoDriver", progId));
        try { return Activator.CreateInstance(type) ?? throw new AscomException(AscomErrorKind.Unreachable, Texts.Format("AscomNoDriver", progId)); }
        catch (Exception e) when (e is BadImageFormatException or COMException { HResult: ClassNotRegistered })
        {
            throw new AscomException(AscomErrorKind.Unreachable,
                progId.EndsWith(".Camera", StringComparison.OrdinalIgnoreCase) ? Texts.Format("AscomCameraDriver32", progId) : Texts.Format("AscomDriver32", progId));
        }
        catch (Exception e) when (e is not (AscomException or OutOfMemoryException)) { throw ErrorOf(e); }
    }

    /// <summary>Uses a member of a COM object.</summary>
    /// <param name="target">The object.</param>
    /// <param name="member">The member's name.</param>
    /// <param name="how">Reading, setting or calling.</param>
    /// <param name="values">The values of its parameters.</param>
    /// <returns>What it gives, or null.</returns>
    /// <exception cref="AscomException">When the driver reports an error.</exception>
    private static object? Invoke(object target, string member, BindingFlags how, params object[] values)
    {
        try { return target.GetType().InvokeMember(member, how, null, target, values, CultureInfo.InvariantCulture); }
        catch (Exception e) when (e is not OutOfMemoryException) { throw ErrorOf(e); }
    }

    /// <summary>Turns a COM error into the app's.</summary>
    /// <param name="error">The error.</param>
    /// <returns>The app's error.</returns>
    private static AscomException ErrorOf(Exception error)
    {
        Exception cause = error is TargetInvocationException { InnerException: { } inner } ? inner : error;
        if (Gone.Contains(cause.HResult)) return new AscomException(AscomErrorKind.Unreachable, cause.Message);
        // ASCOM's own numbers are 0x80040400 to 0x80040FFF; others, such as a missing member, are COM's.
        if ((cause.HResult & 0xFFFFF000) == 0x80040000 && (cause.HResult & 0xFFF) >= 0x400) return AscomException.FromNumber(cause.HResult, cause.Message);
        return new AscomException(cause is MissingMemberException ? AscomErrorKind.NotImplemented : AscomErrorKind.Refused, cause.Message);
    }

    /// <summary>Converts what a driver gives.</summary>
    /// <typeparam name="T">The type wanted.</typeparam>
    /// <param name="value">The value.</param>
    /// <returns>The converted value.</returns>
    /// <exception cref="AscomException">When it is of another kind.</exception>
    private static T ConvertTo<T>(object? value)
    {
        try
        {
            if (typeof(T) == typeof(AscomImage)) return (T)(object)AscomImage.FromArray(value as Array ?? throw new InvalidCastException());
            if (typeof(T) == typeof(string[]))
                return (T)(object)(value as IEnumerable ?? throw new InvalidCastException()).Cast<object?>().Select(v => v?.ToString() ?? "").ToArray();
            if (typeof(T) != typeof(AxisRate[])) return (T)Convert.ChangeType(value, typeof(T), CultureInfo.InvariantCulture)!;
            if (value is not IEnumerable rates) throw new InvalidCastException();
            var list = new List<AxisRate>();
            foreach (object rate in rates)
                list.Add(new AxisRate(ConvertTo<double>(Invoke(rate, "Minimum", BindingFlags.GetProperty)), ConvertTo<double>(Invoke(rate, "Maximum", BindingFlags.GetProperty))));
            return (T)(object)list.ToArray();
        }
        catch (Exception e) when (e is InvalidCastException or FormatException or OverflowException)
        {
            throw new AscomException(AscomErrorKind.Refused, Texts.Get("AlpacaUnclear"));
        }
        catch (COMException e) { throw ErrorOf(e); }
    }

    /// <summary>Lets a COM object go.</summary>
    /// <param name="target">The object.</param>
    private static void Release(object target)
    {
        if (Marshal.IsComObject(target)) Marshal.FinalReleaseComObject(target);
    }
}

/// <summary>
/// A thread in a single-threaded COM apartment that does work in order and handles window messages in between, which
/// drivers with timers or windows of their own rely on.
/// </summary>
[SupportedOSPlatform("windows")]
internal sealed class StaThread : IDisposable
{
    /// <summary>Wakes for any window message.</summary>
    private const uint AllInput = 0x04FF;

    /// <summary>Also wakes for messages that came before the wait.</summary>
    private const uint InputAvailable = 0x0004;

    /// <summary>Takes a message out of the queue.</summary>
    private const uint Remove = 0x0001;

    /// <summary>Waits without a limit.</summary>
    private const uint Infinite = 0xFFFFFFFF;

    /// <summary>The work waiting; also its lock.</summary>
    private readonly Queue<Action> work = new();

    /// <summary>Set when there is work or the thread must end.</summary>
    private readonly AutoResetEvent wake = new(false);

    /// <summary>True once no more work is taken; guarded by <see cref="work"/>.</summary>
    private bool closing;

    /// <summary>Starts the thread.</summary>
    /// <param name="name">Its name, for a debugger.</param>
    public StaThread(string name)
    {
        var thread = new Thread(Loop) { IsBackground = true, Name = name };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
    }

    /// <summary>Does work on the thread, after what was given before.</summary>
    /// <typeparam name="T">The type of its result.</typeparam>
    /// <param name="body">The work.</param>
    /// <param name="cancellationToken">Ends the wait, and skips the work when it has not started.</param>
    /// <returns>The result. Fails as the work does.</returns>
    public Task<T> RunAsync<T>(Func<T> body, CancellationToken cancellationToken)
    {
        var done = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        lock (work)
        {
            if (closing) return Task.FromException<T>(new AscomException(AscomErrorKind.NotConnected, Texts.Get("MountNotConnected")));
            work.Enqueue(() =>
            {
                if (cancellationToken.IsCancellationRequested) return; // the wait below has ended
                try { done.TrySetResult(body()); }
                catch (Exception e) { done.TrySetException(e); }
            });
            wake.Set();
        }
        return done.Task.WaitAsync(cancellationToken);
    }

    /// <summary>Ends the thread after the work it has. Does not wait.</summary>
    public void Dispose()
    {
        lock (work)
        {
            closing = true;
            wake.Set();
        }
    }

    /// <summary>The thread: work and window messages, until it is closed.</summary>
    private void Loop()
    {
        IntPtr[] handles = { wake.SafeWaitHandle.DangerousGetHandle() };
        while (true)
        {
            MsgWaitForMultipleObjectsEx(1, handles, Infinite, AllInput, InputAvailable);
            while (PeekMessage(out Message message, IntPtr.Zero, 0, 0, Remove))
            {
                TranslateMessage(ref message);
                DispatchMessage(ref message);
            }
            while (true)
            {
                Action? next;
                lock (work)
                {
                    if (!work.TryDequeue(out next) && closing) return;
                }
                if (next is null) break;
                next();
            }
        }
    }

    /// <summary>A window message, as Windows lays it out.</summary>
    [StructLayout(LayoutKind.Sequential)]
    private struct Message
    {
        /// <summary>The window.</summary>
        public IntPtr Window;

        /// <summary>Which message.</summary>
        public uint Id;

        /// <summary>Its first value.</summary>
        public IntPtr First;

        /// <summary>Its second value.</summary>
        public IntPtr Second;

        /// <summary>When it was sent.</summary>
        public uint Time;

        /// <summary>The pointer's place, across.</summary>
        public int X;

        /// <summary>The pointer's place, down.</summary>
        public int Y;
    }

    /// <summary>Windows: waits for a handle or a message.</summary>
    /// <param name="count">How many handles.</param>
    /// <param name="handles">The handles.</param>
    /// <param name="milliseconds">The longest wait.</param>
    /// <param name="wakeMask">Which messages end the wait.</param>
    /// <param name="flags">How to wait.</param>
    /// <returns>What ended the wait.</returns>
    [DllImport("user32.dll")]
    private static extern uint MsgWaitForMultipleObjectsEx(uint count, IntPtr[] handles, uint milliseconds, uint wakeMask, uint flags);

    /// <summary>Windows: takes the next message.</summary>
    /// <param name="message">The message.</param>
    /// <param name="window">Whose; zero for all of this thread.</param>
    /// <param name="first">The lowest message; 0 with <paramref name="last"/> 0 for all.</param>
    /// <param name="last">The highest message.</param>
    /// <param name="remove">Whether to take it out.</param>
    /// <returns>False when there is none.</returns>
    [DllImport("user32.dll", EntryPoint = "PeekMessageW")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool PeekMessage(out Message message, IntPtr window, uint first, uint last, uint remove);

    /// <summary>Windows: makes characters of keys.</summary>
    /// <param name="message">The message.</param>
    /// <returns>Whether it did.</returns>
    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool TranslateMessage(ref Message message);

    /// <summary>Windows: hands a message to its window.</summary>
    /// <param name="message">The message.</param>
    /// <returns>What the window says.</returns>
    [DllImport("user32.dll", EntryPoint = "DispatchMessageW")]
    private static extern IntPtr DispatchMessage(ref Message message);
}
