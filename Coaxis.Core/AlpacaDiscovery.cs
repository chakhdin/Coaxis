// Coaxis.Core/AlpacaDiscovery.cs
// Purpose:
//   Finds the telescopes, cameras and focusers of Alpaca servers: asks the local network who is there (Alpaca's discovery protocol, IPv4), or
//   one server by its address, and then asks each server for its devices.
// Copyright (c) 2026 chakhdin
// SPDX-License-Identifier: MIT

using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;

namespace Coaxis.Core;

/// <summary>Finds Alpaca mounts, cameras and focusers.</summary>
/// <param name="http">Sends the requests to the servers; not disposed.</param>
/// <param name="search">Finds servers on the network; null for the real search.</param>
public sealed class AlpacaDiscovery(HttpClient http, Func<CancellationToken, Task<IReadOnlyList<Uri>>>? search = null)
{
    /// <summary>The port that Alpaca servers listen on for the question.</summary>
    private const int DiscoveryPort = 32227;

    /// <summary>The port assumed for a server address without one; the usual port of ASCOM Remote.</summary>
    private const int DefaultPort = 11111;

    /// <summary>How long to wait for a server to list its devices.</summary>
    private static readonly TimeSpan ServerTime = TimeSpan.FromSeconds(5);

    /// <summary>The question, version 1 of the protocol.</summary>
    private static readonly byte[] Question = Encoding.ASCII.GetBytes("alpacadiscovery1");

    /// <summary>Finds servers on the network.</summary>
    private readonly Func<CancellationToken, Task<IReadOnlyList<Uri>>> search =
        search ?? (token => SearchAsync(BroadcastTargets(), TimeSpan.FromSeconds(2), token));

    /// <summary>Lists the telescopes of one server, or of every server that answers on the network.</summary>
    /// <param name="address">A host name or IP address, with or without a port; null or blank searches the network.</param>
    /// <param name="cancellationToken">Cancels it.</param>
    /// <returns>The telescopes, possibly none.</returns>
    /// <exception cref="AscomException">When the address makes no sense or that server fails, or the network cannot be searched.</exception>
    /// <exception cref="OperationCanceledException">When cancelled.</exception>
    public async Task<IReadOnlyList<MountChoice>> FindMountsAsync(string? address, CancellationToken cancellationToken) =>
        (await FindAsync("Telescope", address, cancellationToken).ConfigureAwait(false))
            .Select(d => new MountChoice(DriverKind.Alpaca, d.Root, d.Number, d.Name)).ToArray();

    /// <summary>Lists the cameras of one server, or of every server that answers on the network.</summary>
    /// <param name="address">A host name or IP address, with or without a port; null or blank searches the network.</param>
    /// <param name="cancellationToken">Cancels it.</param>
    /// <returns>The cameras, possibly none.</returns>
    /// <exception cref="AscomException">When the address makes no sense or that server fails, or the network cannot be searched.</exception>
    /// <exception cref="OperationCanceledException">When cancelled.</exception>
    public async Task<IReadOnlyList<CameraChoice>> FindCamerasAsync(string? address, CancellationToken cancellationToken) =>
        (await FindAsync("Camera", address, cancellationToken).ConfigureAwait(false))
            .Select(d => new CameraChoice(DriverKind.Alpaca, d.Root, d.Number, d.Name)).ToArray();

    /// <summary>Lists the focusers of one server, or of every server that answers on the network.</summary>
    /// <param name="address">A host name or IP address, with or without a port; null or blank searches the network.</param>
    /// <param name="cancellationToken">Cancels it.</param>
    /// <returns>The focusers, possibly none.</returns>
    /// <exception cref="AscomException">When the address makes no sense or that server fails, or the network cannot be searched.</exception>
    /// <exception cref="OperationCanceledException">When cancelled.</exception>
    public async Task<IReadOnlyList<FocuserChoice>> FindFocusersAsync(string? address, CancellationToken cancellationToken) =>
        (await FindAsync("Focuser", address, cancellationToken).ConfigureAwait(false))
            .Select(d => new FocuserChoice(DriverKind.Alpaca, d.Root, d.Number, d.Name)).ToArray();

    /// <summary>A device of a server.</summary>
    /// <param name="Id">An identifier that is the same at every address of the server.</param>
    /// <param name="Root">The server's root.</param>
    /// <param name="Number">The device's number on it.</param>
    /// <param name="Name">What the user sees.</param>
    private sealed record Device(string Id, string Root, int Number, string Name);

    /// <summary>Lists the devices of one type of one server, or of every server that answers on the network.</summary>
    /// <param name="type">Alpaca's name for the type.</param>
    /// <param name="address">The server's address; null or blank searches the network.</param>
    /// <param name="cancellationToken">Cancels it.</param>
    /// <returns>The devices, possibly none.</returns>
    /// <exception cref="AscomException">When the address makes no sense or that server fails, or the network cannot be searched.</exception>
    /// <exception cref="OperationCanceledException">When cancelled.</exception>
    private async Task<IReadOnlyList<Device>> FindAsync(string type, string? address, CancellationToken cancellationToken)
    {
        if (!string.IsNullOrWhiteSpace(address))
        {
            Uri server = ServerOf(address) ?? throw new AscomException(AscomErrorKind.Unreachable, Texts.Get("AlpacaBadAddress"));
            return await DevicesOfAsync(server, type, cancellationToken).ConfigureAwait(false);
        }
        IReadOnlyList<Uri> servers = await search(cancellationToken).ConfigureAwait(false);
        IReadOnlyList<Device>[] found = await Task.WhenAll(servers.Distinct().Select(async server =>
        {
            try { return await DevicesOfAsync(server, type, cancellationToken).ConfigureAwait(false); }
            catch (AscomException) { return Array.Empty<Device>(); } // one broken server must not hide the others
        })).ConfigureAwait(false);
        // A server on this PC answers at each of the PC's addresses.
        return found.SelectMany(d => d).DistinctBy(d => d.Id).ToArray();
    }

    /// <summary>Reads an address typed by the user.</summary>
    /// <param name="address">Such as <c>192.168.1.89</c>, <c>mount.local:4567</c> or a whole http address.</param>
    /// <returns>The server's root, or null when it makes no sense.</returns>
    internal static Uri? ServerOf(string address)
    {
        string text = address.Trim();
        bool hasScheme = text.Contains("://", StringComparison.Ordinal);
        if (!Uri.TryCreate(hasScheme ? text : $"http://{text}", UriKind.Absolute, out Uri? uri)) return null;
        if (uri.Host.Length == 0 || (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps)) return null;
        bool hasPort = hasScheme || text.Contains($":{uri.Port}", StringComparison.Ordinal);
        return new UriBuilder(uri.Scheme, uri.Host, hasPort ? uri.Port : DefaultPort).Uri;
    }

    /// <summary>Sends the question and collects the servers that answer in time.</summary>
    /// <param name="targets">From which local address to ask, and whom.</param>
    /// <param name="wait">How long to listen.</param>
    /// <param name="cancellationToken">Cancels it.</param>
    /// <param name="enough">How many servers end the search before the time is up.</param>
    /// <returns>The servers' roots, each once.</returns>
    /// <exception cref="AscomException">When the question could not be sent at all.</exception>
    internal static async Task<IReadOnlyList<Uri>> SearchAsync(
        IReadOnlyList<(IPAddress From, IPEndPoint To)> targets, TimeSpan wait, CancellationToken cancellationToken, int enough = int.MaxValue)
    {
        var found = new HashSet<Uri>();
        string? problem = null;
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        limit.CancelAfter(wait);
        bool[] asked = await Task.WhenAll(targets.Select(t => AskAsync(t.From, t.To))).ConfigureAwait(false);
        cancellationToken.ThrowIfCancellationRequested();
        if (!asked.Contains(true)) throw new AscomException(AscomErrorKind.Unreachable, Texts.Format("AlpacaSearchFailed", problem ?? ""));
        return found.ToArray();

        // Asks from one network adapter. Returns whether the question went out.
        async Task<bool> AskAsync(IPAddress from, IPEndPoint to)
        {
            try
            {
                using var udp = new UdpClient(new IPEndPoint(from, 0)) { EnableBroadcast = true };
                await udp.SendAsync(Question, to, limit.Token).ConfigureAwait(false);
                await udp.SendAsync(Question, to, limit.Token).ConfigureAwait(false); // a datagram can get lost
                while (true)
                {
                    try
                    {
                        UdpReceiveResult answer = await udp.ReceiveAsync(limit.Token).ConfigureAwait(false);
                        if (PortIn(answer.Buffer) is { } port)
                        {
                            lock (found)
                            {
                                found.Add(new UriBuilder(Uri.UriSchemeHttp, answer.RemoteEndPoint.Address.ToString(), port).Uri);
                                if (found.Count >= enough) limit.Cancel();
                            }
                        }
                    }
                    catch (OperationCanceledException) { return true; } // the time is up
                    catch (SocketException) { await Task.Yield(); } // Windows reports here that nobody listens at an address
                }
            }
            catch (OperationCanceledException) { return true; }
            catch (SocketException e)
            {
                problem = e.Message; // this adapter has no network; the others may
                return false;
            }
        }
    }

    /// <summary>Reads the answer to the question.</summary>
    /// <param name="answer">The datagram.</param>
    /// <returns>The server's port, or null when it is not an answer.</returns>
    private static int? PortIn(byte[] answer)
    {
        try
        {
            using JsonDocument json = JsonDocument.Parse(answer);
            return AlpacaDevice.Field(json.RootElement, "AlpacaPort") is { ValueKind: JsonValueKind.Number } p && p.TryGetInt32(out int port)
                && port is > 0 and <= IPEndPoint.MaxPort ? port : null;
        }
        catch (JsonException) { return null; }
    }

    /// <summary>Everybody on each network of this PC, and this PC itself.</summary>
    /// <returns>The local addresses to ask from and the addresses to ask.</returns>
    internal static IReadOnlyList<(IPAddress From, IPEndPoint To)> BroadcastTargets()
    {
        var targets = new List<(IPAddress, IPEndPoint)> { (IPAddress.Loopback, new IPEndPoint(IPAddress.Loopback, DiscoveryPort)) };
        try
        {
            foreach (UnicastIPAddressInformation a in NetworkInterface.GetAllNetworkInterfaces()
                .Where(n => n.OperationalStatus == OperationalStatus.Up && n.NetworkInterfaceType != NetworkInterfaceType.Loopback)
                .SelectMany(n => n.GetIPProperties().UnicastAddresses)
                .Where(a => a.Address.AddressFamily == AddressFamily.InterNetwork))
            {
                byte[] all = a.Address.GetAddressBytes(), mask = a.IPv4Mask.GetAddressBytes();
                for (int i = 0; i < all.Length; i++) all[i] |= (byte)~mask[i];
                targets.Add((a.Address, new IPEndPoint(new IPAddress(all), DiscoveryPort)));
            }
        }
        catch (NetworkInformationException) { } // this PC itself can still be asked
        return targets;
    }

    /// <summary>Asks a server for its devices of one type.</summary>
    /// <param name="server">The server's root.</param>
    /// <param name="wanted">Alpaca's name for the type.</param>
    /// <param name="cancellationToken">Cancels it.</param>
    /// <returns>The devices.</returns>
    /// <exception cref="AscomException">When the server cannot be reached in time or fails.</exception>
    private async Task<IReadOnlyList<Device>> DevicesOfAsync(Uri server, string wanted, CancellationToken cancellationToken)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        limit.CancelAfter(ServerTime);
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, new Uri(server, "/management/v1/configureddevices"));
            JsonElement devices = await AlpacaDevice.SendAsync(http, request, limit.Token).ConfigureAwait(false);
            if (devices.ValueKind != JsonValueKind.Array) return Array.Empty<Device>();
            var found = new List<Device>();
            foreach (JsonElement d in devices.EnumerateArray())
            {
                if (AlpacaDevice.Field(d, "DeviceType") is not { ValueKind: JsonValueKind.String } type
                    || !string.Equals(type.GetString(), wanted, StringComparison.OrdinalIgnoreCase)
                    || AlpacaDevice.Field(d, "DeviceNumber") is not { ValueKind: JsonValueKind.Number } n || !n.TryGetInt32(out int number)) continue;
                string? name = AlpacaDevice.Field(d, "DeviceName") is { ValueKind: JsonValueKind.String } s ? s.GetString() : null;
                string root = server.GetLeftPart(UriPartial.Authority);
                string? id = AlpacaDevice.Field(d, "UniqueID") is { ValueKind: JsonValueKind.String } u ? u.GetString() : null;
                found.Add(new Device(string.IsNullOrWhiteSpace(id) ? $"{root}/{number}" : id, root, number, string.IsNullOrWhiteSpace(name) ? root : name));
            }
            return found;
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            throw new AscomException(AscomErrorKind.Unreachable, Texts.Get("AlpacaNoAnswer"));
        }
    }
}
