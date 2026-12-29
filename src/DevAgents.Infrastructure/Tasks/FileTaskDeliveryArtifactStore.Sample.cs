// -----------------------------------------------------------------------
// <copyright file="FileTaskDeliveryArtifactStore.Sample.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

#if DEBUG
using System.Runtime.InteropServices;

using DevAgents.Application.Contracts.Dtos;

namespace DevAgents.Infrastructure.Tasks;

public sealed partial class FileTaskDeliveryArtifactStore
{
    internal (string Checkout, int Task)? SampleTrial { get; set; }

    private static void CollectSampleTrial(string filesDir, string candidate, long limit, ref long total,
        List<TaskDeliveryArtifactEntry> entries, HashSet<string> seen, List<string> warnings)
    {
        // Only snapshot the desktop runtime and fixtures. Never copy the live workspace or a parent folder.
        var root = AppContext.BaseDirectory;
        var files = Directory.EnumerateFiles(root).Where(file => Path.GetFileName(file) is
            "DevAgents.exe" or "DevAgents" or "DevAgents.runtimeconfig.json" or "DevAgents.deps.json" or "appsettings.json"
            || Path.GetExtension(file) is ".dll" or ".so" or ".dylib");
        var options = new EnumerationOptions() { RecurseSubdirectories = true, AttributesToSkip = FileAttributes.ReparsePoint, };
        var rid = RuntimeInformation.RuntimeIdentifier;
        var platform = rid.Split('-')[0];
        foreach (var name in new[] { "samples", Path.Combine("runtimes", platform), Path.Combine("runtimes", rid), })
        {
            var folder = Path.Combine(root, name);
            if (Directory.Exists(folder) && new DirectoryInfo(folder).LinkTarget is null)
            {
                files = files.Concat(Directory.EnumerateFiles(folder, "*", options));
            }
        }

        CollectFromDirectory(root, filesDir, limit, ref total, entries, seen, warnings, DeliveryTrial.PREFIX, files);
        var inventory = Path.Combine(filesDir, DeliveryTrial.INVENTORY);
        var hashes = entries.Where(entry => entry.RelativePath.StartsWith(DeliveryTrial.PREFIX, StringComparison.Ordinal))
            .Select(entry => $"{entry.Sha256} {entry.RelativePath[DeliveryTrial.PREFIX.Length..]}");
        File.WriteAllLines(inventory, new[] { candidate, rid, }.Concat(hashes));
        var size = new FileInfo(inventory).Length;
        entries.Add(new(DeliveryTrial.INVENTORY, TaskDeliveryArtifactCategory.Other, size, Sha256: FileDigest(inventory)));
        total += size;
    }
}
#endif