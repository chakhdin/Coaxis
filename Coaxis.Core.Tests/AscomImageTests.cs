// Coaxis.Core.Tests/AscomImageTests.cs
// Purpose:
//   Tests for reading ASCOM pictures: COM arrays, Alpaca's binary form and its JSON.
// Copyright (c) 2026 chakhdin
// SPDX-License-Identifier: MIT

using System.Net;
using System.Text;
using Coaxis.Core;

namespace Coaxis.Core.Tests;

/// <summary>Tests for <see cref="AscomImage"/> and how <see cref="AlpacaDevice"/> gets one.</summary>
public class AscomImageTests
{
    /// <summary>A server with one answer, which notes what the app accepts.</summary>
    /// <param name="body">The answer.</param>
    /// <param name="mediaType">Its type.</param>
    private sealed class FakeServer(byte[] body, string mediaType) : HttpMessageHandler
    {
        /// <summary>The Accept header of the last request.</summary>
        public string Accepted { get; private set; } = "";

        /// <inheritdoc/>
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Accepted = request.Headers.Accept.ToString();
            var content = new ByteArrayContent(body);
            content.Headers.TryAddWithoutValidation("Content-Type", mediaType);
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = content });
        }
    }

    /// <summary>Gets a picture from a server.</summary>
    /// <param name="server">The server.</param>
    /// <returns>The picture.</returns>
    private static Task<AscomImage> Get(FakeServer server) =>
        new AlpacaDevice(new HttpClient(server), new Uri("http://cam:1"), "camera", 0).GetAsync<AscomImage>("ImageArray", CancellationToken.None);

    /// <summary>Makes a binary answer.</summary>
    /// <param name="error">The error number.</param>
    /// <param name="type">The type of the pixels.</param>
    /// <param name="rank">2, or 3 with planes.</param>
    /// <param name="size">Width, height and planes.</param>
    /// <param name="write">Writes the pixels or the error message.</param>
    /// <returns>The body.</returns>
    private static byte[] Bytes(int error, int type, int rank, (int, int, int) size, Action<BinaryWriter> write)
    {
        var body = new MemoryStream();
        using var writer = new BinaryWriter(body);
        // Version, error, two transaction numbers, start of the data, type in the camera and as sent, rank, sizes.
        foreach (int n in new[] { 1, error, 7, 8, 44, 2, type, rank, size.Item1, size.Item2, size.Item3 }) writer.Write(n);
        write(writer);
        return body.ToArray();
    }

    /// <summary>The binary form is asked for, and read in every type of pixel that servers send.</summary>
    /// <param name="type">The type's number.</param>
    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    [InlineData(6)]
    [InlineData(8)]
    [InlineData(9)]
    public async Task ReadsBytes(int type)
    {
        int[] values = { 0, 1, 2, 100, 101, 200 };
        var server = new FakeServer(Bytes(0, type, 2, (2, 3, 0), w =>
        {
            foreach (int v in values)
            {
                switch (type)
                {
                    case 1: w.Write((short)v); break;
                    case 2: w.Write(v); break;
                    case 3: w.Write((double)v); break;
                    case 4: w.Write((float)v); break;
                    case 6: w.Write((byte)v); break;
                    case 8: w.Write((ushort)v); break;
                    default: w.Write((uint)v); break;
                }
            }
        }), "application/imagebytes; charset=utf-8");
        AscomImage image = await Get(server);
        Assert.StartsWith("application/imagebytes", server.Accepted);
        Assert.Equal((2, 3, 1), (image.Width, image.Height, image.Planes));
        Assert.Equal(values, image.Values);
    }

    /// <summary>16-bit pixels above 32767 stay positive.</summary>
    [Fact]
    public async Task BrightPixelsStayPositive() =>
        Assert.Equal(new[] { 65535 }, (await Get(new FakeServer(Bytes(0, 8, 2, (1, 1, 0), w => w.Write(ushort.MaxValue)), "application/imagebytes"))).Values);

    /// <summary>Colour planes are kept.</summary>
    [Fact]
    public async Task ReadsPlanes()
    {
        AscomImage image = await Get(new FakeServer(Bytes(0, 6, 3, (1, 2, 3), w => w.Write(new byte[] { 1, 2, 3, 4, 5, 6 })), "application/imagebytes"));
        Assert.Equal((1, 2, 3), (image.Width, image.Height, image.Planes));
        Assert.Equal(new[] { 1, 2, 3, 4, 5, 6 }, image.Values);
    }

    /// <summary>An error in binary form keeps its kind and words; a damaged picture is refused.</summary>
    [Fact]
    public async Task ReportsErrors()
    {
        AscomException e = await Assert.ThrowsAsync<AscomException>(() =>
            Get(new FakeServer(Bytes(0x407, 0, 0, (0, 0, 0), w => w.Write(Encoding.UTF8.GetBytes("no camera"))), "application/imagebytes")));
        Assert.Equal((AscomErrorKind.NotConnected, "no camera"), (e.Kind, e.Message));
        byte[][] damaged =
        {
            Array.Empty<byte>(), new byte[44], Bytes(0, 8, 2, (100, 100, 0), w => w.Write(0)), Bytes(0, 8, 2, (int.MaxValue, int.MaxValue, 0), _ => { }),
            Bytes(0, 8, 2, (-1, 5, 0), _ => { }), Bytes(0, 77, 2, (1, 1, 0), w => w.Write(0)),
        };
        foreach (byte[] body in damaged)
            Assert.Equal(Texts.Get("AlpacaUnclear"), (await Assert.ThrowsAsync<AscomException>(() => Get(new FakeServer(body, "application/imagebytes")))).Message);
    }

    /// <summary>A server without the binary form answers in JSON, column by column.</summary>
    /// <param name="value">The value in the answer.</param>
    /// <param name="planes">The planes expected; 0 when the answer makes no sense.</param>
    [Theory]
    [InlineData("[[1,2,3],[4,5,6]]", 1)]
    [InlineData("[[[1,2,3]],[[4,5,6]]]", 3)]
    [InlineData("[[1,2,3],[4,5]]", 0)]
    [InlineData("[[[1,2,3]],[[4,5]]]", 0)]
    [InlineData("[[1,\"x\"]]", 0)]
    [InlineData("[]", 0)]
    [InlineData("5", 0)]
    public async Task ReadsJson(string value, int planes)
    {
        var server = new FakeServer(Encoding.UTF8.GetBytes($$"""{"Type":2,"Rank":2,"Value":{{value}},"ErrorNumber":0,"ErrorMessage":""}"""), "application/json");
        if (planes == 0)
        {
            Assert.Equal(Texts.Get("AlpacaUnclear"), (await Assert.ThrowsAsync<AscomException>(() => Get(server))).Message);
            return;
        }
        AscomImage image = await Get(server);
        Assert.Equal((2, planes == 1 ? 3 : 1, planes), (image.Width, image.Height, image.Planes));
        Assert.Equal(new[] { 1, 2, 3, 4, 5, 6 }, image.Values);
    }

    /// <summary>The arrays of COM drivers: numbers of any size, with and without planes.</summary>
    [Fact]
    public void ReadsArrays()
    {
        AscomImage plain = AscomImage.FromArray(new[,] { { 1, 2, 3 }, { 4, 5, 6 } });
        Assert.Equal((2, 3, 1), (plain.Width, plain.Height, plain.Planes));
        Assert.Equal(new[] { 1, 2, 3, 4, 5, 6 }, plain.Values);
        Assert.Equal(plain.Values, AscomImage.FromArray(new short[,] { { 1, 2, 3 }, { 4, 5, 6 } }).Values);
        Assert.Equal(plain.Values, AscomImage.FromArray(new object[,] { { 1, 2, 3 }, { 4, 5, 6 } }).Values);
        AscomImage colour = AscomImage.FromArray(new[,,] { { { 1, 2, 3 } }, { { 4, 5, 6 } } });
        Assert.Equal((2, 1, 3), (colour.Width, colour.Height, colour.Planes));
        Assert.Throws<InvalidCastException>(() => AscomImage.FromArray(new[] { 1, 2 }));
    }
}
