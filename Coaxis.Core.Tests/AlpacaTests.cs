// Coaxis.Core.Tests/AlpacaTests.cs
// Purpose:
//   Tests for AlpacaDevice and AlpacaDiscovery with made-up servers: the requests they send, how they read answers and
//   errors, and the search of the network on this machine's own loopback address. Also the mount and the camera the user picked.
// Copyright (c) 2026 chakhdin
// SPDX-License-Identifier: MIT

using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using Coaxis.Core;

namespace Coaxis.Core.Tests;

/// <summary>Tests for the Alpaca classes and <see cref="MountChoice"/>.</summary>
public class AlpacaTests
{
    /// <summary>A server that answers in code.</summary>
    /// <param name="answer">Gives the status and body for a request.</param>
    private sealed class FakeServer(Func<HttpRequestMessage, (HttpStatusCode Status, string Body)> answer) : HttpMessageHandler
    {
        /// <summary>Method, address and form of each request, in order.</summary>
        public List<string> Requests { get; } = new();

        /// <inheritdoc/>
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            string form = request.Content is null ? "" : await request.Content.ReadAsStringAsync(cancellationToken);
            lock (Requests) Requests.Add($"{request.Method} {request.RequestUri} {form}");
            (HttpStatusCode status, string body) = answer(request);
            return new HttpResponseMessage(status) { Content = new StringContent(body) };
        }
    }

    /// <summary>Makes telescope 2 of a server.</summary>
    /// <param name="server">The server.</param>
    /// <returns>The device.</returns>
    private static AlpacaDevice Device(FakeServer server) => new(new HttpClient(server), new Uri("http://10.0.0.5:11111"), "telescope", 2);

    /// <summary>A server that always gives the same answer.</summary>
    /// <param name="body">The answer.</param>
    /// <param name="status">The status.</param>
    /// <returns>The server.</returns>
    private static FakeServer Always(string body, HttpStatusCode status = HttpStatusCode.OK) => new(_ => (status, body));

    /// <summary>A read is a GET with the parameters in the address, and gives the value in its type.</summary>
    [Fact]
    public async Task ReadsValues()
    {
        FakeServer server = Always("""{"Value":[{"Maximum":3.5,"Minimum":0.5}],"ErrorNumber":0,"ErrorMessage":""}""");
        AxisRate[] rates = await Device(server).GetAsync<AxisRate[]>("AxisRates", CancellationToken.None, ("Axis", 1));
        Assert.Equal(new[] { new AxisRate(0.5, 3.5) }, rates);
        Assert.StartsWith("GET http://10.0.0.5:11111/api/v1/telescope/2/axisrates?Axis=1&ClientID=", server.Requests[0]);
        Assert.Contains("&ClientTransactionID=", server.Requests[0]);
        Assert.True(await Device(Always("""{"Value":true}""")).GetAsync<bool>("Connected", CancellationToken.None));
        Assert.Equal(-12.5, await Device(Always("""{"value":-12.5}""")).GetAsync<double>("Declination", CancellationToken.None));
    }

    /// <summary>A command is a PUT with the parameters in the form, with a decimal point in every language.</summary>
    [Fact]
    public async Task SendsCommands()
    {
        FakeServer server = Always("""{"ErrorNumber":0}""");
        await Device(server).CallAsync("MoveAxis", CancellationToken.None, ("Axis", 0), ("Rate", -0.5));
        await Device(server).SetAsync("Tracking", true, CancellationToken.None);
        Assert.StartsWith("PUT http://10.0.0.5:11111/api/v1/telescope/2/moveaxis Axis=0&Rate=-0.5&ClientID=", server.Requests[0]);
        Assert.StartsWith("PUT http://10.0.0.5:11111/api/v1/telescope/2/tracking Tracking=True&ClientID=", server.Requests[1]);
    }

    /// <summary>The errors of the device keep their kind and words.</summary>
    /// <param name="number">The number in the answer.</param>
    /// <param name="kind">The kind expected.</param>
    [Theory]
    [InlineData(0x400, AscomErrorKind.NotImplemented)]
    [InlineData(0x401, AscomErrorKind.Refused)]
    [InlineData(0x407, AscomErrorKind.NotConnected)]
    [InlineData(0x408, AscomErrorKind.Parked)]
    [InlineData(0x500, AscomErrorKind.Refused)]
    public async Task ReportsTheDevicesErrors(int number, AscomErrorKind kind)
    {
        AlpacaDevice device = Device(Always($$"""{"ErrorNumber":{{number}},"ErrorMessage":"the reason"}"""));
        AscomException e = await Assert.ThrowsAsync<AscomException>(() => device.CallAsync("AbortSlew", CancellationToken.None));
        Assert.Equal((kind, "the reason"), (e.Kind, e.Message));
    }

    /// <summary>A refused request, a nonsense answer and an unreachable server are told apart.</summary>
    [Fact]
    public async Task ReportsTheServersErrors()
    {
        static async Task<AscomException> Error(FakeServer server) =>
            await Assert.ThrowsAsync<AscomException>(() => Device(server).GetAsync<bool>("Connected", CancellationToken.None));

        Assert.Contains("no such device", (await Error(Always("no such device", HttpStatusCode.BadRequest))).Message);
        Assert.Equal(Texts.Get("AlpacaUnclear"), (await Error(Always("<html>"))).Message);
        Assert.Equal(Texts.Get("AlpacaUnclear"), (await Error(Always("{}"))).Message);
        Assert.Equal(AscomErrorKind.Unreachable, (await Error(new FakeServer(_ => throw new HttpRequestException("no route")))).Kind);
    }

    /// <summary>What a user types as an address becomes the server's root.</summary>
    /// <param name="typed">What is typed.</param>
    /// <param name="expected">The root, or null.</param>
    [Theory]
    [InlineData("192.168.1.89", "http://192.168.1.89:11111/")]
    [InlineData(" mount.local:4567 ", "http://mount.local:4567/")]
    [InlineData("mount:80", "http://mount/")]
    [InlineData("http://mount/setup", "http://mount/")]
    [InlineData("https://mount:444", "https://mount:444/")]
    [InlineData("ftp://mount", null)]
    [InlineData("two words", null)]
    public void ReadsTypedAddresses(string typed, string? expected) => Assert.Equal(expected, AlpacaDiscovery.ServerOf(typed)?.ToString());

    /// <summary>The search lists the telescopes of every server once, and a broken server does not hide the others.</summary>
    [Fact]
    public async Task ListsTelescopes()
    {
        const string Devices = """
            {"Value":[{"DeviceName":"Sky","DeviceType":"Telescope","DeviceNumber":1,"UniqueID":"a"},
                      {"DeviceName":"Cam","DeviceType":"Camera","DeviceNumber":0,"UniqueID":"b"}]}
            """;
        var server = new FakeServer(r => r.RequestUri!.Host == "broken" ? (HttpStatusCode.InternalServerError, "") : (HttpStatusCode.OK, Devices));
        Uri[] servers = { new("http://broken:1"), new("http://one:2"), new("http://127.0.0.1:2") };
        var discovery = new AlpacaDiscovery(new HttpClient(server), _ => Task.FromResult<IReadOnlyList<Uri>>(servers));
        MountChoice found = Assert.Single(await discovery.FindMountsAsync(null, CancellationToken.None));
        Assert.Equal(new MountChoice(DriverKind.Alpaca, "http://one:2", 1, "Sky"), found);
        Assert.Equal("http://two:11111", Assert.Single(await discovery.FindMountsAsync("two", CancellationToken.None)).Address);
        await Assert.ThrowsAsync<AscomException>(() => discovery.FindMountsAsync("broken", CancellationToken.None));
        await Assert.ThrowsAsync<AscomException>(() => discovery.FindMountsAsync("ftp://x", CancellationToken.None));
    }

    /// <summary>The same search lists the cameras.</summary>
    [Fact]
    public async Task ListsCameras()
    {
        FakeServer server = Always("""
            {"Value":[{"DeviceName":"Sky","DeviceType":"Telescope","DeviceNumber":1},{"DeviceName":"Cam","DeviceType":"camera","DeviceNumber":3}]}
            """);
        var discovery = new AlpacaDiscovery(new HttpClient(server), _ => Task.FromResult<IReadOnlyList<Uri>>(new Uri[] { new("http://one:2") }));
        Assert.Equal(new CameraChoice(DriverKind.Alpaca, "http://one:2", 3, "Cam"), Assert.Single(await discovery.FindCamerasAsync(null, CancellationToken.None)));
    }

    /// <summary>The same search lists the focusers.</summary>
    [Fact]
    public async Task ListsFocusers()
    {
        FakeServer server = Always("""
            {"Value":[{"DeviceName":"Sky","DeviceType":"Telescope","DeviceNumber":1},{"DeviceName":"Foc","DeviceType":"focuser","DeviceNumber":2}]}
            """);
        var discovery = new AlpacaDiscovery(new HttpClient(server), _ => Task.FromResult<IReadOnlyList<Uri>>(new Uri[] { new("http://one:2") }));
        Assert.Equal(new FocuserChoice(DriverKind.Alpaca, "http://one:2", 2, "Foc"), Assert.Single(await discovery.FindFocusersAsync(null, CancellationToken.None)));
    }

    /// <summary>The question goes out over UDP, and the port in the answer gives the server.</summary>
    [Fact]
    public async Task AsksTheNetwork()
    {
        using var responder = new UdpClient(new IPEndPoint(IPAddress.Loopback, 0));
        using var end = new CancellationTokenSource();
        Task answers = AnswerAsync();
        IReadOnlyList<Uri> found = await AlpacaDiscovery.SearchAsync(
            new[] { (IPAddress.Loopback, (IPEndPoint)responder.Client.LocalEndPoint!) }, TimeSpan.FromSeconds(30), CancellationToken.None, enough: 1);
        Assert.Equal(new Uri("http://127.0.0.1:4321"), Assert.Single(found));
        await answers;

        async Task AnswerAsync()
        {
            UdpReceiveResult question = await responder.ReceiveAsync(end.Token);
            Assert.Equal("alpacadiscovery1", Encoding.ASCII.GetString(question.Buffer));
            await responder.SendAsync(Encoding.ASCII.GetBytes("nonsense"), question.RemoteEndPoint, end.Token);
            await responder.SendAsync(Encoding.ASCII.GetBytes("""{"AlpacaPort":4321}"""), question.RemoteEndPoint, end.Token);
        }
    }

    /// <summary>
    /// The search asks this PC and every network it is on, at the broadcast address. The system's own routing, asked
    /// through a socket, names an address that must be among them.
    /// </summary>
    [Fact]
    public void AsksEveryNetworkOfThisPc()
    {
        IReadOnlyList<(IPAddress From, IPEndPoint To)> targets = AlpacaDiscovery.BroadcastTargets();
        Assert.Contains((IPAddress.Loopback, new IPEndPoint(IPAddress.Loopback, 32227)), targets);
        Assert.All(targets, t => Assert.Equal((AddressFamily.InterNetwork, 32227), (t.From.AddressFamily, t.To.Port)));

        using var probe = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp);
        try { probe.Connect(new IPEndPoint(IPAddress.Parse("192.0.2.1"), 9)); } // sends nothing, only picks the route
        catch (SocketException) { return; } // a PC without a network has no route to compare with
        IPAddress own = ((IPEndPoint)probe.LocalEndPoint!).Address;
        IPAddress to = Assert.Single(targets, t => t.From.Equals(own)).To.Address;
        byte[] from = own.GetAddressBytes(), all = to.GetAddressBytes();
        int host = 0; // the bits after the network's part, which are all 1 in the broadcast address
        while (host < 32 && (all[3 - host / 8] >> (host % 8) & 1) == 1) host++;
        Assert.All(Enumerable.Range(host, 32 - host), bit => Assert.Equal(from[3 - bit / 8] >> (bit % 8) & 1, all[3 - bit / 8] >> (bit % 8) & 1));
    }

    /// <summary>A choice survives being saved, and stays the same mount whatever its name.</summary>
    [Fact]
    public void ChoiceIsSaved()
    {
        var choice = new MountChoice(DriverKind.Ascom, "EQMOD.Telescope", 0, "EQMOD", UsesPulseGuiding: true);
        Assert.Equal(choice, JsonSerializer.Deserialize<MountChoice>(JsonSerializer.Serialize(choice)));
        Assert.True(choice.IsSameMount(choice with { Address = "eqmod.telescope", Name = "x", UsesPulseGuiding = false }));
        Assert.False(choice.IsSameMount(choice with { Kind = DriverKind.Alpaca }));
        Assert.False(choice.IsSameMount(null));
    }

    /// <summary>A camera survives being saved, and stays the same camera whatever its name.</summary>
    [Fact]
    public void CameraChoiceIsSaved()
    {
        var choice = new CameraChoice(DriverKind.Alpaca, "http://one:2", 3, "Cam");
        Assert.Equal(choice, JsonSerializer.Deserialize<CameraChoice>(JsonSerializer.Serialize(choice)));
        Assert.True(choice.IsSameCamera(choice with { Address = "HTTP://one:2", Name = "x" }));
        Assert.False(choice.IsSameCamera(choice with { Number = 0 }));
        Assert.False(choice.IsSameCamera(null));
    }

    /// <summary>On Windows, a driver that does not exist is reported by its name.</summary>
    [Fact, Trait("Category", "WindowsOnly")]
    public async Task MissingComDriverIsReported()
    {
        if (!OperatingSystem.IsWindows()) return;
        var choice = new MountChoice(DriverKind.Ascom, "Coaxis.NoSuchDriver", 0, "None");
        MountException e = await Assert.ThrowsAsync<MountException>(() => choice.CreateController().ConnectAsync(CancellationToken.None));
        Assert.Contains("Coaxis.NoSuchDriver", e.Message);
    }

    /// <summary>On Windows, a COM object answers on its own thread: properties, methods and errors.</summary>
    [Fact, Trait("Category", "WindowsOnly")]
    public async Task TalksToAComObject()
    {
        if (!OperatingSystem.IsWindows()) return;
        using IAscomDevice device = await ComDevice.OpenAsync("Scripting.Dictionary", CancellationToken.None); // part of Windows
        await device.CallAsync("Add", CancellationToken.None, ("Key", "a"), ("Item", 5));
        Assert.Equal(1, await device.GetAsync<int>("Count", CancellationToken.None));
        Assert.Equal(5.0, await device.GetAsync<double>("Item", CancellationToken.None, ("Key", "a")));
        await Assert.ThrowsAsync<AscomException>(() => device.SetAsync("CompareMode", 1, CancellationToken.None)); // not once it has items
        await Assert.ThrowsAsync<AscomException>(() => device.CallAsync("NoSuchMember", CancellationToken.None));
    }
}
