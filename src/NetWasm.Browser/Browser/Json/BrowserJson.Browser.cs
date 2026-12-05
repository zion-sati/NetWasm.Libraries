// Copyright (c) 2026 Zion Sati and NetWasm contributors (https://github.com/zion-sati/NetWasm).
// SPDX-License-Identifier: MIT

using System.Runtime.InteropServices.JavaScript;
using System.Threading;
using System.Threading.Tasks;
using NetWasm.Browser.Interop;

namespace NetWasm.Browser;

// The browser side of BrowserJson: build/js/json.mjs flattens parsed values into columns and rebuilds them to write.
public static partial class BrowserJson
{
    private const string Module = "NetWasm.Browser.json";

    private static partial BrowserJsonReader ParseColumns(string json, string schema) =>
        TakeColumns(BrowserResult.TakeInt32(JsParse(json, schema)));

    private static partial string StringifyColumns(string schema, BrowserJsonWriter writer) =>
        JsStringify(schema, writer.PackedText(), writer.Lengths(), writer.Numbers(), writer.Shape());

    private static partial Task<BrowserJsonReader>? ParseResponseColumnsAsync(FetchResponse response, string schema,
        CancellationToken cancellationToken) =>
        response.BodyForInterop is BrowserFetchBody body ? ParseBodyAsync(body, schema, cancellationToken) : null;

    // The body is parsed in the browser, so its text never crosses to C#.
    private static async Task<BrowserJsonReader> ParseBodyAsync(BrowserFetchBody body, string schema, CancellationToken cancellationToken)
    {
        using var abort = BrowserAbortSignal.From(cancellationToken);
        var result = await JsParseResponse(body.ClaimId(), schema, abort.Id).ConfigureAwait(false);
        return TakeColumns(BrowserFetchClient.Check.Int32(result, cancellationToken));
    }

    /// <summary>A reader over the columns handle <paramref name="id"/>, which stays held.</summary>
    internal static BrowserJsonReader ReadColumns(int id) =>
        new(JsColumnString(id), JsColumnLengths(id), JsColumnNumbers(id), JsColumnShape(id));

    private static BrowserJsonReader TakeColumns(int id)
    {
        try
        {
            return ReadColumns(id);
        }
        finally
        {
            CoreInterop.Release(id);
        }
    }

    [JSImport("parse", Module)] private static partial int JsParse(string text, string schema);
    [JSImport("parseResponse", Module)] private static partial Task<int> JsParseResponse(int responseId, string schema, int abortId);
    [JSImport("columnString", Module)] private static partial string JsColumnString(int id);
    [JSImport("columnLengths", Module)] private static partial int[] JsColumnLengths(int id);
    [JSImport("columnNumbers", Module)] private static partial double[] JsColumnNumbers(int id);
    [JSImport("columnShape", Module)] private static partial int[] JsColumnShape(int id);
    [JSImport("stringify", Module)] private static partial string JsStringify(string schema, string text, int[] lengths, double[] numbers, int[] shape);
}
