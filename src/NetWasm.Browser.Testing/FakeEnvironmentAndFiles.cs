// Copyright (c) 2026 Zion Sati and NetWasm contributors (https://github.com/zion-sati/NetWasm).
// SPDX-License-Identifier: MIT

using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;

namespace NetWasm.Browser.Testing;

/// <summary>An <see cref="IBrowserEnvironment"/> whose values a test sets; setting a value to something new raises its
/// event.</summary>
public sealed class FakeBrowserEnvironment : IBrowserEnvironment
{
    private readonly Dictionary<string, bool> mediaQueries = new();
    private readonly List<FakeMediaQuery> watchers = new();
    private bool isOnline = true;
    private bool isVisible = true;
    private ColorScheme colorScheme;
    private bool prefersReducedMotion;
    private double devicePixelRatio = 1;
    private IReadOnlyList<string> languages = new[] { "en-US" };

    /// <inheritdoc/>
    public event EventHandler? OnlineChanged;

    /// <inheritdoc/>
    public event EventHandler? VisibilityChanged;

    /// <inheritdoc/>
    public event EventHandler? ColorSchemeChanged;

    /// <inheritdoc/>
    public event EventHandler? PrefersReducedMotionChanged;

    /// <inheritdoc/>
    public event EventHandler? DevicePixelRatioChanged;

    /// <inheritdoc/>
    public event EventHandler? LanguagesChanged;

    /// <inheritdoc/>
    public JavaScriptRealm Realm { get; set; } = JavaScriptRealm.Window;

    /// <inheritdoc/>
    public bool IsOnline { get => isOnline; set => Set(ref isOnline, value, OnlineChanged); }

    /// <inheritdoc/>
    public bool IsVisible { get => isVisible; set => Set(ref isVisible, value, VisibilityChanged); }

    /// <inheritdoc/>
    public ColorScheme ColorScheme
    {
        get => colorScheme;
        set
        {
            if (colorScheme == value) return;
            colorScheme = value;
            ColorSchemeChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    /// <inheritdoc/>
    public bool PrefersReducedMotion { get => prefersReducedMotion; set => Set(ref prefersReducedMotion, value, PrefersReducedMotionChanged); }

    /// <inheritdoc/>
    public double DevicePixelRatio
    {
        get => devicePixelRatio;
        set
        {
            if (devicePixelRatio.Equals(value)) return;
            devicePixelRatio = value;
            DevicePixelRatioChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    /// <inheritdoc/>
    public IReadOnlyList<string> Languages
    {
        get => languages;
        set
        {
            languages = value ?? throw new ArgumentNullException(nameof(value));
            LanguagesChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    /// <summary>Sets whether <paramref name="query"/> matches; watchers of it raise <see cref="IMediaQuery.Changed"/>
    /// when the result changes. Unset queries do not match.</summary>
    public void SetMediaQuery(string query, bool matches)
    {
        if (query is null) throw new ArgumentNullException(nameof(query));
        var before = mediaQueries.TryGetValue(query, out var old) && old;
        mediaQueries[query] = matches;
        if (before == matches) return;
        foreach (var watcher in watchers.ToArray())
        {
            if (watcher.Query == query) watcher.Raise();
        }
    }

    /// <inheritdoc/>
    public IMediaQuery WatchMediaQuery(string query)
    {
        if (query is null) throw new ArgumentNullException(nameof(query));
        if (Realm != JavaScriptRealm.Window) throw new PlatformNotSupportedException("Media queries need a page.");
        var watcher = new FakeMediaQuery(this, query);
        watchers.Add(watcher);
        return watcher;
    }

    private void Set(ref bool field, bool value, EventHandler? changed)
    {
        if (field == value) return;
        field = value;
        changed?.Invoke(this, EventArgs.Empty);
    }

    private sealed class FakeMediaQuery : IMediaQuery
    {
        private readonly FakeBrowserEnvironment owner;
        private bool disposed;

        public FakeMediaQuery(FakeBrowserEnvironment owner, string query)
        {
            this.owner = owner;
            Query = query;
        }

        public event EventHandler? Changed;

        public string Query { get; }

        public bool Matches
        {
            get
            {
                if (disposed) throw new ObjectDisposedException(nameof(IMediaQuery));
                return owner.mediaQueries.TryGetValue(Query, out var matches) && matches;
            }
        }

        public void Raise() => Changed?.Invoke(this, EventArgs.Empty);

        public void Dispose()
        {
            disposed = true;
            Changed = null;
            owner.watchers.Remove(this);
        }
    }
}

/// <summary>An <see cref="IFilePicker"/> that answers with files a test queues.</summary>
public sealed class FakeFilePicker : IFilePicker
{
    private readonly Queue<BrowserFile[]?> answers = new();

    /// <inheritdoc/>
    public bool IsSupported { get; set; } = true;

    /// <summary>The options of the last pick.</summary>
    public FilePickOptions? LastOptions { get; private set; }

    /// <summary>The number of picks so far.</summary>
    public int PickCount { get; private set; }

    /// <summary>Queues the files the next pick returns.</summary>
    public void Enqueue(params BrowserFile[] files) => answers.Enqueue(files ?? throw new ArgumentNullException(nameof(files)));

    /// <summary>Queues a cancelled pick.</summary>
    public void EnqueueCancel() => answers.Enqueue(null);

    /// <inheritdoc/>
    public async Task<BrowserFile?> PickAsync(FilePickOptions? options = null, CancellationToken cancellationToken = default)
    {
        FakeTurn.Advance();
        var files = await PickMultipleAsync(options, cancellationToken).ConfigureAwait(false);
        return files.Count == 0 ? null : files[0];
    }

    /// <inheritdoc/>
    public Task<IReadOnlyList<BrowserFile>> PickMultipleAsync(FilePickOptions? options = null, CancellationToken cancellationToken = default)
    {
        FakeTurn.Advance();
        cancellationToken.ThrowIfCancellationRequested();
        if (!IsSupported) throw new PlatformNotSupportedException("The fake file picker is set as unsupported.");
        LastOptions = options;
        PickCount++;
        var answer = answers.Count == 0 ? null : answers.Dequeue();
        return Task.FromResult<IReadOnlyList<BrowserFile>>(answer ?? Array.Empty<BrowserFile>());
    }
}

/// <summary>A file a <see cref="FakeFileSaver"/> saved.</summary>
public sealed class SavedFile
{
    internal SavedFile(string name, byte[] content, FileSaveOptions options, FileSaveMethod method)
    {
        Name = name;
        Content = content;
        Options = options;
        Method = method;
    }

    /// <summary>The suggested name.</summary>
    public string Name { get; }

    /// <summary>What was saved.</summary>
    public byte[] Content { get; }

    /// <summary>The options it was saved with.</summary>
    public FileSaveOptions Options { get; }

    /// <summary>How it was saved.</summary>
    public FileSaveMethod Method { get; }
}

/// <summary>An <see cref="IFileSaver"/> that records what it saves.</summary>
public sealed class FakeFileSaver : IFileSaver
{
    private readonly List<SavedFile> saved = new();

    /// <inheritdoc/>
    public bool IsSupported { get; set; } = true;

    /// <summary>How saves report being saved; <see cref="FileSaveMethod.None"/> simulates the user cancelling.</summary>
    public FileSaveMethod Method { get; set; } = FileSaveMethod.Download;

    /// <summary>Every file saved, in order; a write stream counts once it is disposed.</summary>
    public IReadOnlyList<SavedFile> Saved => saved;

    /// <inheritdoc/>
    public Task<FileSaveMethod> SaveAsync(string suggestedName, byte[] content, FileSaveOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        FakeTurn.Advance();
        if (suggestedName is null) throw new ArgumentNullException(nameof(suggestedName));
        if (content is null) throw new ArgumentNullException(nameof(content));
        Check(cancellationToken);
        if (Method != FileSaveMethod.None)
        {
            saved.Add(new SavedFile(suggestedName, (byte[])content.Clone(), options ?? new FileSaveOptions(), Method));
        }

        return Task.FromResult(Method);
    }

    /// <inheritdoc/>
    public Task<Stream?> OpenWriteAsync(string suggestedName, FileSaveOptions? options = null, CancellationToken cancellationToken = default)
    {
        FakeTurn.Advance();
        if (suggestedName is null) throw new ArgumentNullException(nameof(suggestedName));
        Check(cancellationToken);
        if (Method == FileSaveMethod.None) return Task.FromResult<Stream?>(null);
        return Task.FromResult<Stream?>(new RecordingStream(this, suggestedName, options ?? new FileSaveOptions()));
    }

    private void Check(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!IsSupported) throw new PlatformNotSupportedException("The fake file saver is set as unsupported.");
    }

    private sealed class RecordingStream : MemoryStream
    {
        private readonly FakeFileSaver owner;
        private readonly string name;
        private readonly FileSaveOptions options;
        private bool recorded;

        public RecordingStream(FakeFileSaver owner, string name, FileSaveOptions options)
        {
            this.owner = owner;
            this.name = name;
            this.options = options;
        }

        protected override void Dispose(bool disposing)
        {
            if (!recorded)
            {
                recorded = true;
                owner.saved.Add(new SavedFile(name, ToArray(), options, owner.Method));
            }

            base.Dispose(disposing);
        }
    }
}
