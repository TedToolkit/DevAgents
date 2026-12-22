// -----------------------------------------------------------------------
// <copyright file="WindowsCodexInstallation.cs" company="TedToolkit">
// Copyright (c) TedToolkit. All rights reserved.
// Licensed under the LGPL-3.0 license. See COPYING, COPYING.LESSER file in the project root for full license information.
// </copyright>
// -----------------------------------------------------------------------

using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace DevAgents.Infrastructure.Agents;

[SupportedOSPlatform("windows")]
internal static partial class WindowsCodexInstallation
{
    private const string PACKAGE_FAMILY = "OpenAI.Codex_2p2nqsd0c76g0";

    private const int INSUFFICIENT_BUFFER = 122;

    public static unsafe string? Find()
    {
        uint count = 0;
        uint length = 0;
        if (GetPackagesByPackageFamily(PACKAGE_FAMILY, ref count, null, ref length, null) != INSUFFICIENT_BUFFER)
        {
            return null;
        }

        var names = new nint[count];
        var buffer = new char[length];
        fixed (nint* namePointer = names)
        {
            fixed (char* bufferPointer = buffer)
            {
                if (GetPackagesByPackageFamily(PACKAGE_FAMILY, ref count, namePointer, ref length, bufferPointer) != 0)
                {
                    return null;
                }

                foreach (var name in names)
                {
                    var fullName = Marshal.PtrToStringUni(name);
                    if (fullName is null || GetPackageDirectory(fullName) is not { } directory)
                    {
                        continue;
                    }

                    var candidate = Path.Combine(directory, "app", "resources", "codex.exe");
                    if (File.Exists(candidate))
                    {
                        return candidate;
                    }
                }
            }
        }

        return null;
    }

    private static unsafe string? GetPackageDirectory(string fullName)
    {
        uint length = 0;
        if (GetPackagePathByFullName(fullName, ref length, null) != INSUFFICIENT_BUFFER)
        {
            return null;
        }

        var buffer = new char[length];
        fixed (char* pointer = buffer)
        {
            return GetPackagePathByFullName(fullName, ref length, pointer) == 0
                ? Marshal.PtrToStringUni((nint)pointer)
                : null;
        }
    }

    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [LibraryImport("kernel32.dll", EntryPoint = "GetPackagesByPackageFamily", StringMarshalling = StringMarshalling.Utf16)]
    private static unsafe partial int GetPackagesByPackageFamily(
        string packageFamilyName, ref uint count, nint* packageFullNames, ref uint bufferLength, char* buffer);

    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [LibraryImport("kernel32.dll", StringMarshalling = StringMarshalling.Utf16)]
    private static unsafe partial int GetPackagePathByFullName(string packageFullName, ref uint pathLength, char* path);
}