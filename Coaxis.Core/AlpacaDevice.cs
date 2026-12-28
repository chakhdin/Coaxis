// Coaxis.Core/AlpacaDevice.cs
// Purpose:
//   An ASCOM device on the network, through the Alpaca device API: one HTTP request per property or method, with the
//   answer and any error of the device in JSON. Pictures come in binary when the server can do that.
// Copyright (c) 2026 chakhdin
// SPDX-License-Identifier: MIT

using System.Globalization;
using System.Net.Http.Headers;
using System.Text.Json;

namespace Coaxis.Core;

/// <summary>A device of an Alpaca server.</summary>
/// <param name="http">Sends the requests; not disposed.</param>
/// <param name="server">The server's root, such as <c>http://192.168.1.89:11111</c>.</param>
/// <param name="deviceType">The type in lower case, such as <c>telescope</c>.</param>
/// <param name="number">The device's number on that server, 0 or more.</param>
public sealed class AlpacaDevice(HttpClient http, Uri server, string deviceType, int number) : IAscomDevice
{
    /// <summary>The answer has no other form than this; names are matched without regard to case.</summary>
    private static readonly JsonSerializerOptions Json = new() { PropertyNameCaseInsensitive = true };

    /// <summary>Identifies this run of the app in the device's log; a random number says nothing about the user.</summary>
    private static readonly int ClientId = Random.Shared.Next(1, 65536);

    /// <summary>The number of the last request.</summary>
    private static int transaction;

    /// <summary>
    /// A client for devices on the local network, shared by all of them. Requests have no time limit of their own: whoever
    /// asks sets it.
    /// </summary>
    public static HttpClient SharedClient { get; } = new(new SocketsHttpHandler
    {
        UseProxy = false, AllowAutoRedirect = false, ConnectTimeout = TimeSpan.FromSeconds(5),
    })
    { Timeout = Timeout.InfiniteTimeSpan };

    /// <inheritdoc/>
    public async Task<T> GetAsync<T>(string member, CancellationToken cancellationToken, params (string Name, object Value)[] arguments)
    {
        string query = string.Join('&', Fields(arguments).Select(f => $"{f.Key}={Uri.EscapeDataString(f.Value)}"));
        using var request = new HttpRequestMessage(HttpMethod.Get, $"{Address(member)}?{query}");
        if (typeof(T) == typeof(AscomImage)) return (T)(object)await GetImageAsync(request, cancellationToken).ConfigureAwait(false);
        JsonElement value = await SendAsync(http, request, cancellationToken).ConfigureAwait(false);
        try { return value.Deserialize<T>(Json) ?? throw Unclear(); }
        catch (Exception e) when (e is JsonException or InvalidOperationException or NotSupportedException) { throw Unclear(); }
    }

    /// <inheritdoc/>
    public Task SetAsync(string property, object value, CancellationToken cancellationToken) => CallAsync(property, cancellationToken, (property, value));

    /// <inheritdoc/>
    public async Task CallAsync(string method, CancellationToken cancellationToken, params (string Name, object Value)[] arguments)
    {
        using var request = new HttpRequestMessage(HttpMethod.Put, Address(method)) { Content = new FormUrlEncodedContent(Fields(arguments)) };
        await SendAsync(http, request, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Does nothing: there is no connection of its own to close.</summary>
    public void Dispose() { }

    /// <summary>Sends a request to an Alpaca server and reads the answer.</summary>
    /// <param name="http">Sends it.</param>
    /// <param name="request">The request.</param>
    /// <param name="cancellationToken">Cancels it.</param>
    /// <returns>The answer's value; undefined when it has none.</returns>
    /// <exception cref="AscomException">When the server cannot be reached, or the device reports an error.</exception>
    /// <exception cref="OperationCanceledException">When cancelled.</exception>
    internal static Task<JsonElement> SendAsync(HttpClient http, HttpRequestMessage request, CancellationToken cancellationToken) =>
        SendAsync(http, request, async response =>
        {
            using JsonDocument answer = await ParseAsync(response, cancellationToken).ConfigureAwait(false);
            return ValueOf(answer) is { } value ? value.Clone() : default;
        }, cancellationToken);

    /// <summary>Sends a request to an Alpaca server.</summary>
    /// <typeparam name="T">The type of the result.</typeparam>
    /// <param name="http">Sends it.</param>
    /// <param name="request">The request.</param>
    /// <param name="read">Reads the answer of a server that took the request.</param>
    /// <param name="cancellationToken">Cancels it.</param>
    /// <returns>What was read.</returns>
    /// <exception cref="AscomException">When the server cannot be reached, or the device reports an error.</exception>
    /// <exception cref="OperationCanceledException">When cancelled.</exception>
    private static async Task<T> SendAsync<T>(HttpClient http, HttpRequestMessage request, Func<HttpResponseMessage, Task<T>> read, CancellationToken cancellationToken)
    {
        try
        {
            using HttpResponseMessage response = await http.SendAsync(request, cancellationToken).ConfigureAwait(false);
            // Any status but success means that the server did not take the request; the body says why, as plain text.
            if (!response.IsSuccessStatusCode)
            {
                string body = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
                throw new AscomException(AscomErrorKind.Refused, Texts.Format("AlpacaStatus", (int)response.StatusCode, body.Length > 200 ? body[..200] : body));
            }
            return await read(response).ConfigureAwait(false);
        }
        catch (JsonException) { throw Unclear(); }
        catch (Exception e) when (e is HttpRequestException or IOException) { throw new AscomException(AscomErrorKind.Unreachable, e.Message); }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            // The handler gave up connecting; nobody cancelled.
            throw new AscomException(AscomErrorKind.Unreachable, Texts.Get("AlpacaNoAnswer"));
        }
    }

    /// <summary>Gets a picture, asking for the binary form, which is many times faster than JSON.</summary>
    /// <param name="request">The request for it.</param>
    /// <param name="cancellationToken">Cancels it.</param>
    /// <returns>The picture.</returns>
    /// <exception cref="AscomException">When there is none.</exception>
    private Task<AscomImage> GetImageAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue(AscomImage.BytesMediaType));
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json", 0.5));
        return SendAsync(http, request, async response =>
        {
            if (string.Equals(response.Content.Headers.ContentType?.MediaType, AscomImage.BytesMediaType, StringComparison.OrdinalIgnoreCase))
                return AscomImage.FromBytes(await response.Content.ReadAsByteArrayAsync(cancellationToken).ConfigureAwait(false)) ?? throw Unclear();
            using JsonDocument answer = await ParseAsync(response, cancellationToken).ConfigureAwait(false);
            try { return (ValueOf(answer) is { } value ? AscomImage.FromJson(value) : null) ?? throw Unclear(); }
            catch (Exception e) when (e is InvalidOperationException or FormatException) { throw Unclear(); }
        }, cancellationToken);
    }

    /// <summary>Reads an answer's body as JSON.</summary>
    /// <param name="response">The answer.</param>
    /// <param name="cancellationToken">Cancels it.</param>
    /// <returns>The document, for the caller to dispose.</returns>
    private static async Task<JsonDocument> ParseAsync(HttpResponseMessage response, CancellationToken cancellationToken)
    {
        await using Stream body = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
        return await JsonDocument.ParseAsync(body, default, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>The value in an answer.</summary>
    /// <param name="answer">The answer.</param>
    /// <returns>The value, or null when there is none.</returns>
    /// <exception cref="AscomException">When the device reports an error instead.</exception>
    private static JsonElement? ValueOf(JsonDocument answer)
    {
        int error = Field(answer.RootElement, "ErrorNumber") is { ValueKind: JsonValueKind.Number } n && n.TryGetInt32(out int i) ? i : 0;
        if (error != 0) throw AscomException.FromNumber(error, Field(answer.RootElement, "ErrorMessage") is { ValueKind: JsonValueKind.String } m ? m.GetString() : null);
        return Field(answer.RootElement, "Value");
    }

    /// <summary>Finds a field of a JSON object, whatever the case of its name.</summary>
    /// <param name="json">The object; anything else has no fields.</param>
    /// <param name="name">The name.</param>
    /// <returns>The value, or null.</returns>
    internal static JsonElement? Field(JsonElement json, string name)
    {
        if (json.ValueKind != JsonValueKind.Object) return null;
        foreach (JsonProperty p in json.EnumerateObject())
            if (string.Equals(p.Name, name, StringComparison.OrdinalIgnoreCase)) return p.Value;
        return null;
    }

    /// <summary>The error for an answer that is not what the API promises.</summary>
    /// <returns>The error.</returns>
    private static AscomException Unclear() => new(AscomErrorKind.Refused, Texts.Get("AlpacaUnclear"));

    /// <summary>The address of a member; the API wants it in lower case.</summary>
    /// <param name="member">The member's name.</param>
    /// <returns>The address, without a query.</returns>
    private Uri Address(string member) => new(server, $"/api/v1/{deviceType}/{number}/{member.ToLowerInvariant()}");

    /// <summary>The fields of a request: the parameters, and the numbers that identify it.</summary>
    /// <param name="arguments">The parameters.</param>
    /// <returns>Names and values as text, the same in every language.</returns>
    private static IEnumerable<KeyValuePair<string, string>> Fields((string Name, object Value)[] arguments) => arguments
        .Select(a => KeyValuePair.Create(a.Name, Convert.ToString(a.Value, CultureInfo.InvariantCulture) ?? ""))
        .Append(KeyValuePair.Create("ClientID", ClientId.ToString(CultureInfo.InvariantCulture)))
        .Append(KeyValuePair.Create("ClientTransactionID", ((uint)Interlocked.Increment(ref transaction)).ToString(CultureInfo.InvariantCulture)));
}
