// Copyright (c) 2026 Zion Sati and NetWasm contributors (https://github.com/zion-sati/NetWasm).
// SPDX-License-Identifier: MIT

using System;
using System.IO;
using System.Runtime.InteropServices.JavaScript;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using NetWasm.Browser;

/// <summary>Files without a gesture: in-memory files, and what each realm supports.</summary>
internal static class FilesChecks
{
    public static async Task Run(Checks c)
    {
        using (var file = BrowserFile.FromBytes("a.txt", Encoding.UTF8.GetBytes("hello"), "text/plain"))
        {
            c.True(file.Name == "a.txt" && file.Size == 5 && file.ContentType == "text/plain", "in-memory file metadata");
            c.True(await file.ReadAllTextAsync() == "hello", "in-memory file text");
            await using var stream = file.OpenReadStream();
            var buffer = new byte[5];
            c.True(await stream.ReadAsync(buffer) == 5 && buffer[4] == (byte)'o', "in-memory file stream");
        }

        var page = BrowserEnvironment.Realm == JavaScriptRealm.Window;
        c.True(FilePicker.IsSupported == page && FileSaver.IsSupported == page, "pickers only in a page");
        if (!page)
        {
            await c.ThrowsAsync<PlatformNotSupportedException>(() => FilePicker.PickAsync(), "no picker in a worker");
            await c.ThrowsAsync<PlatformNotSupportedException>(() => FileSaver.SaveAsync("x", new byte[1]), "no saver in a worker");
        }
    }
}

/// <summary>Files from real clicks (fixtures/Suite/files.mjs).</summary>
public static partial class FilesGesture
{
    [JSExport("pickOne")]
    public static async Task<string> PickOne()
    {
        var options = new FilePickOptions();
        options.Accept.Add(".txt");
        using var file = await FilePicker.PickAsync(options);
        if (file is null)
        {
            return "null";
        }

        var text = await file.ReadAllTextAsync();
        await using var stream = file.OpenReadStream();
        var piece = new byte[4];
        var streamed = new StringBuilder();
        int n;
        while ((n = await stream.ReadAsync(piece)) > 0)
        {
            streamed.Append(Encoding.UTF8.GetString(piece, 0, n));
        }

        stream.Position = 6;
        var tail = new byte[16];
        var tailLength = await stream.ReadAsync(tail);
        return file.Name + "|" + file.Size + "|" + file.ContentType + "|" + text + "|" + streamed + "|" +
            Encoding.UTF8.GetString(tail, 0, tailLength) + "|" + (file.LastModified.Year > 2000 ? "dated" : "undated");
    }

    [JSExport("pickMany")]
    public static async Task<string> PickMany()
    {
        var files = await FilePicker.PickMultipleAsync();
        var names = new StringBuilder();
        foreach (var file in files)
        {
            names.Append(file.Name).Append(';');
            file.Dispose();
        }

        return files.Count + ":" + names;
    }

    [JSExport("pickCancelled")]
    public static async Task<string> PickCancelled()
    {
        using var cts = new CancellationTokenSource(4000);
        try
        {
            var file = await FilePicker.PickAsync(cancellationToken: cts.Token);
            return file is null ? "null" : "picked";
        }
        catch (OperationCanceledException)
        {
            return "cancelled";
        }
    }

    [JSExport("pickBig")]
    public static async Task<string> PickBig()
    {
        using var file = await FilePicker.PickAsync();
        if (file is null)
        {
            return "null";
        }

        await using var stream = file.OpenReadStream();
        var buffer = new byte[65536];
        long total = 0, bad = 0;
        int n;
        while ((n = await stream.ReadAsync(buffer)) > 0)
        {
            for (var i = 0; i < n; i++)
            {
                bad += buffer[i] ^ (int)((total + i) % 251);
            }

            total += n;
        }

        return total + ":" + bad;
    }

    [JSExport("saveDownload")]
    public static async Task<int> SaveDownload() =>
        (int)await FileSaver.SaveAsync("out.txt", Encoding.UTF8.GetBytes("saved by C#"), new FileSaveOptions { ContentType = "text/plain", UsePicker = false });

    [JSExport("writeDownload")]
    public static async Task<string> WriteDownload()
    {
        var stream = await FileSaver.OpenWriteAsync("parts.txt", new FileSaveOptions { ContentType = "text/plain", UsePicker = false });
        if (stream is null)
        {
            return "null";
        }

        await using (stream)
        {
            await stream.WriteAsync(Encoding.UTF8.GetBytes("one,"));
            await stream.WriteAsync(Encoding.UTF8.GetBytes("two,"));
            await stream.WriteAsync(Encoding.UTF8.GetBytes("three"));
        }

        return "written";
    }

    // The save dialog path (showSaveFilePicker; files.mjs stubs it, as Playwright cannot answer the real one).
    [JSExport("savePicker")]
    public static async Task<int> SavePicker() =>
        (int)await FileSaver.SaveAsync("picked.txt", Encoding.UTF8.GetBytes("via picker"), new FileSaveOptions { ContentType = "text/plain" });

    [JSExport("writePicker")]
    public static async Task<string> WritePicker()
    {
        var stream = await FileSaver.OpenWriteAsync("streamed.txt", new FileSaveOptions { ContentType = "text/plain" });
        if (stream is null)
        {
            return "null";
        }

        await using (stream)
        {
            await stream.WriteAsync(Encoding.UTF8.GetBytes("a,"));
            await stream.WriteAsync(Encoding.UTF8.GetBytes("b"));
        }

        return "written";
    }

    // The user cancels the dialog: SaveAsync reports None, OpenWriteAsync returns null.
    [JSExport("saveCancelled")]
    public static async Task<string> SaveCancelled()
    {
        var saved = await FileSaver.SaveAsync("no.txt", new byte[] { 1 });
        var stream = await FileSaver.OpenWriteAsync("no.txt");
        return saved + "|" + (stream is null ? "null" : "stream");
    }

    // File hand-off, worker side: the file shared by the page under the token, read; then a receive that nobody
    // answers, cancelled. Returns "name=text;cancelled;<live slots>,<live handles>".
    [JSExport("receiveShared")]
    public static async Task<string> ReceiveShared(string token)
    {
        string got;
        using (var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10)))
        using (var file = await BrowserFiles.ReceiveAsync(token, timeout.Token))
        {
            got = file.Name + "=" + await file.ReadAllTextAsync();
        }

        string cancelled;
        try
        {
            using var soon = new CancellationTokenSource(TimeSpan.FromMilliseconds(200));
            using var nobody = await BrowserFiles.ReceiveAsync("no-such-token", soon.Token);
            cancelled = "answered";
        }
        catch (OperationCanceledException)
        {
            cancelled = "cancelled";
        }

        return got + ";" + cancelled + ";" + CoreChecks.LiveCounts();
    }

    [JSExport("filesLiveCounts")]
    public static string LiveCounts() => CoreChecks.LiveCounts();
}
