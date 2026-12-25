using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Security;
using System.Security.AccessControl;
using System.Security.Principal;
using Microsoft.Win32.SafeHandles;

namespace BrimDeck.Native;

// Give the account moving its data access to a new or empty folder. Never elevate the move itself.
internal static class DataFolderAccess
{
    internal const string Switch = "--grant-data-folder";
    internal enum Result { Granted, Failed, Cancelled }

    // A helper must not accept a path or account from its command line. Only the copy of BrimDeck
    // that opened the dialog sends them, and only to the process it started.
    internal static async Task<Result> RequestAsync(string folder)
    {
        try
        {
            using var identity = WindowsIdentity.GetCurrent();
            if (identity.User is not { } user) return Result.Failed;
            var name = HelperRights.PipeName("DataFolder");
            using var pipe = new NamedPipeServerStream(name, PipeDirection.Out, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous);
            var start = new ProcessStartInfo(Environment.ProcessPath!)
            {
                UseShellExecute = true, Verb = "runas", WorkingDirectory = AppContext.BaseDirectory,
                ArgumentList = { Switch, name }
            };
            using var process = Process.Start(start);
            if (process is null) return Result.Failed;
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
            await pipe.WaitForConnectionAsync(timeout.Token).ConfigureAwait(false);
            if (HelperRights.ClientOf(pipe) != process.Id) return Result.Failed;
            // UAC may have started the helper under a different administrator's account.
            using (var writer = new BinaryWriter(pipe, System.Text.Encoding.UTF8, leaveOpen: true))
            {
                writer.Write(user.Value);
                writer.Write(folder);
            }
            await process.WaitForExitAsync(timeout.Token).ConfigureAwait(false);
            return process.ExitCode == 0 ? Result.Granted : Result.Failed;
        }
        catch (Win32Exception ex) when (ex.NativeErrorCode == 1223) { return Result.Cancelled; }
        catch (Exception ex) when (Expected(ex) || ex is OperationCanceledException) { return Result.Failed; }
    }

    internal static int RunElevated(string name)
    {
        if (!HelperRights.Elevated || name.Split('.') is not ["BrimDeck", "DataFolder", var pid, var nonce]
            || !uint.TryParse(pid, out uint parent) || !Guid.TryParseExact(nonce, "N", out _)) return 1;
        try
        {
            using var pipe = new NamedPipeClientStream(".", name, PipeDirection.In, PipeOptions.None, TokenImpersonationLevel.Identification);
            pipe.Connect(10000);
            if (HelperRights.ServerOf(pipe) != parent || !HelperRights.IsThisProgram(parent)) return 1;
            using var reader = new BinaryReader(pipe);
            var user = new SecurityIdentifier(reader.ReadString());
            return user.IsAccountSid() && Grant(reader.ReadString(), user) ? 0 : 1;
        }
        catch (Exception ex) when (Expected(ex) || ex is TimeoutException or FormatException) { return 1; }
    }

    // Inheritable rights also affect existing children. Do not grant them over someone else's files,
    // even for a move of just one part, which normally accepts a nonempty folder.
    internal static bool CanGrant(string folder)
    {
        try
        {
            if (folder.Length <= 3 || !char.IsAsciiLetter(folder[0]) || folder[1..3] != @":\" || folder != Path.GetFullPath(folder)
                || new DriveInfo(folder[..3]).DriveType is not (DriveType.Fixed or DriveType.Removable)
                || Core.DataHome.Within(AppContext.BaseDirectory, folder)
                || Core.DataHome.Within(folder, Environment.GetFolderPath(Environment.SpecialFolder.Windows))) return false;
            // Check ancestors first. Do not enumerate through a junction, even during the preview.
            string at = folder[..3];
            var invalid = Path.GetInvalidFileNameChars();
            foreach (var part in folder[3..].Split('\\'))
            {
                if (part.Length == 0 || part[^1] is '.' or ' ' || part.IndexOfAny(invalid) >= 0) return false;
                at = Path.Combine(at, part);
                try
                {
                    if ((File.GetAttributes(at) & (FileAttributes.Directory | FileAttributes.ReparsePoint)) != FileAttributes.Directory) return false;
                }
                catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException) { }
            }
            return !Directory.Exists(folder) || !Directory.EnumerateFileSystemEntries(folder).Any();
        }
        catch (Exception ex) when (Expected(ex)) { return false; }
    }

    internal static bool Grant(string folder, SecurityIdentifier user)
    {
        if (!CanGrant(folder)) return false;
        // Keep each directory open without sharing write/delete while descending, so a checked
        // component cannot be replaced by a junction. Change the ACL on the checked handle itself.
        var held = new Stack<SafeFileHandle>();
        try
        {
            string at = folder[..3];
            foreach (var part in folder[3..].Split('\\'))
            {
                at = Path.Combine(at, part);
                if (!Directory.Exists(at) && !CreateDirectory(at, IntPtr.Zero)) return false;
                const uint attributes = 0x80, readControl = 0x20000, writeDac = 0x40000;
                const uint backupSemantics = 0x02000000, openReparsePoint = 0x00200000;
                var handle = CreateFile(at, attributes | (at == folder ? readControl | writeDac : 0),
                    FileShare.Read, IntPtr.Zero, FileMode.Open, backupSemantics | openReparsePoint, IntPtr.Zero);
                held.Push(handle);
                if (handle.IsInvalid || !GetFileInformationByHandleEx(handle, 9 /* FileAttributeTagInfo */, out var info, 8)
                    || (info.Attributes & (FileAttributes.Directory | FileAttributes.ReparsePoint)) != FileAttributes.Directory) return false;
            }
            if (Directory.EnumerateFileSystemEntries(folder).Any()) return false;
            new FolderRights(held.Peek()).Allow(user);
            return true;
        }
        catch (Exception ex) when (Expected(ex)) { return false; }
        finally { foreach (var handle in held) handle.Dispose(); }
    }

    private sealed class FolderRights(SafeFileHandle handle)
        : ObjectSecurity<FileSystemRights>(true, ResourceType.FileObject, handle, AccessControlSections.Access)
    {
        internal void Allow(SecurityIdentifier user)
        {
            AddAccessRule(new AccessRule<FileSystemRights>(user, FileSystemRights.Modify | FileSystemRights.Synchronize,
                InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit, PropagationFlags.None, AccessControlType.Allow));
            Persist(handle, AccessControlSections.Access);
        }
    }

    private static bool Expected(Exception ex) => ex is IOException or UnauthorizedAccessException or ArgumentException
        or NotSupportedException or SecurityException or Win32Exception or InvalidOperationException or PrivilegeNotHeldException;

    [StructLayout(LayoutKind.Sequential)]
    private struct AttributeTag { public FileAttributes Attributes; public uint ReparseTag; }
    [DllImport("kernel32", CharSet = CharSet.Unicode)]
    private static extern bool CreateDirectory(string path, IntPtr security);
    [DllImport("kernel32", CharSet = CharSet.Unicode)]
    private static extern SafeFileHandle CreateFile(string path, uint access, FileShare share, IntPtr security, FileMode mode, uint flags, IntPtr template);
    [DllImport("kernel32")]
    private static extern bool GetFileInformationByHandleEx(SafeFileHandle handle, int kind, out AttributeTag info, uint size);
}
