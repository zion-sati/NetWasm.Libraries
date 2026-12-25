// Copyright (c) 2026 Zion Sati and NetWasm contributors (https://github.com/zion-sati/NetWasm).
// SPDX-License-Identifier: MIT

using System;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.Build.Framework;
using Microsoft.Build.Utilities;

/// <summary>
/// Writes a ported library's sources under its mirror's names: the namespaces the mirror families cover move from
/// Microsoft.Extensions.* to NetWasm.Extensions.*, and nothing else changes. Each copy keeps its line numbers and names
/// the original file, so diagnostics and debug information point at the source.
/// </summary>
public sealed class MirrorSources : Task
{
    [Required]
    public ITaskItem[] Sources { get; set; }

    /// <summary>Where the copies go, one directory for each project and target framework.</summary>
    [Required]
    public string OutputDirectory { get; set; }

    /// <summary>The namespaces under Microsoft.Extensions that have a mirror.</summary>
    [Required]
    public string[] MirroredNamespaces { get; set; }

    /// <summary>The namespaces under Microsoft.Extensions that the mirrors take from Microsoft's own packages.</summary>
    [Required]
    public string[] MicrosoftNamespaces { get; set; }

    [Output]
    public ITaskItem[] Copies { get; set; }

    public override bool Execute()
    {
        // A package name such as NetWasm.Microsoft.Extensions.Options in a message becomes the mirror's too.
        var mirrored = new Regex(@"(?<![\w.])(NetWasm\.)?Microsoft\.Extensions\.(?=(" + Alternatives(MirroredNamespaces) + @")\b)");
        var unknown = new Regex(@"\bMicrosoft\.Extensions\.(?!(" + Alternatives(MicrosoftNamespaces) + @")\b)[\w.]*");
        Directory.CreateDirectory(OutputDirectory);
        Copies = new ITaskItem[Sources.Length];
        for (var index = 0; index < Sources.Length; index++)
        {
            var source = Sources[index].GetMetadata("FullPath");
            var text = mirrored.Replace(File.ReadAllText(source), "NetWasm.Extensions.");
            var stray = unknown.Match(text);
            if (stray.Success)
            {
                Log.LogError(
                    null, "NWMR001", null, source, 0, 0, 0, 0,
                    "The mirror has no name for '{0}': add its namespace to MirroredNamespaces when it has a mirror, or to MicrosoftNamespaces when the mirrors use Microsoft's package.",
                    stray.Value);
                continue;
            }

            // The index keeps files of one name in different directories apart, and the compiler's input order.
            var copy = Path.Combine(OutputDirectory, index.ToString("D3") + "." + Path.GetFileName(source));
            var contents = "#line 1 \"" + source + "\"\n" + text;
            if (!File.Exists(copy) || File.ReadAllText(copy) != contents)
            {
                File.WriteAllText(copy, contents, new UTF8Encoding(false));
            }

            Copies[index] = new TaskItem(copy);
        }

        return !Log.HasLoggedErrors;
    }

    private static string Alternatives(string[] names) => string.Join("|", Array.ConvertAll(names, Regex.Escape));
}
