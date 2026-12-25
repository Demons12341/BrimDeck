using System.IO;
using System.Security.AccessControl;
using System.Security.Principal;
using BrimDeck;
using BrimDeck.Native;

// Real permissions on our own temporary folders. No UAC prompt and no change to the user's data.
internal static class DataFolderAccessChecks
{
    internal static int Run()
    {
        using var identity = WindowsIdentity.GetCurrent();
        var user = identity.User!;
        var root = Directory.CreateTempSubdirectory("BrimDeck-DataAccess-");
        var from = root.CreateSubdirectory("from");
        var target = root.CreateSubdirectory("empty folder 空目录");
        static DirectorySecurity Rights(DirectoryInfo dir) => dir.GetAccessControl(AccessControlSections.Access);
        var original = Rights(target);
        try
        {
            var parent = Rights(root).GetSecurityDescriptorBinaryForm();
            var readOnly = new DirectorySecurity();
            readOnly.SetAccessRuleProtection(true, false);
            readOnly.AddAccessRule(new FileSystemAccessRule(user, FileSystemRights.ReadAndExecute, AccessControlType.Allow));
            target.SetAccessControl(readOnly);
            var denied = SettingsWindow.CheckDataTarget(null, from.FullName, target.FullName);
            if (!denied.CanGrant || !denied.Checks.Any(c => c.Denied) || target.EnumerateFileSystemInfos().Any())
                throw new InvalidOperationException($"Expected the grant action on an empty read-only folder: {string.Join(", ", denied.Checks)}");
            if (!DataFolderAccess.Grant(target.FullName, user)) throw new InvalidOperationException("Grant on the empty folder failed");
            var access = Rights(target).GetAccessRules(true, false, typeof(SecurityIdentifier)).Cast<FileSystemAccessRule>();
            if (access.Any(rule => rule.IdentityReference != user || (rule.FileSystemRights & ~(FileSystemRights.Modify | FileSystemRights.Synchronize)) != 0))
                throw new InvalidOperationException("The grant must be limited to Modify for the requesting user");
            var allowed = SettingsWindow.CheckDataTarget(null, from.FullName, target.FullName);
            if (allowed.CanGrant || allowed.Checks.Any(c => !c.Ok) || target.EnumerateFileSystemInfos().Any())
                throw new InvalidOperationException("Recheck should pass without the grant action or a leftover probe");
            var sub = target.CreateSubdirectory("child");
            string file = Path.Combine(sub.FullName, "sample");
            File.WriteAllText(file, "test");
            File.Delete(file);
            if (DataFolderAccess.Grant(target.FullName, user)) throw new InvalidOperationException("The folder is no longer empty");
            string missing = Path.Combine(root.FullName, "new", "data");
            if (!DataFolderAccess.Grant(missing, user) || !Directory.Exists(missing))
                throw new InvalidOperationException("Grant on a missing folder failed");
            if (!parent.SequenceEqual(Rights(root).GetSecurityDescriptorBinaryForm()))
                throw new InvalidOperationException("Parent permissions changed");
            foreach (string path in new[] { root.Root.FullName, AppContext.BaseDirectory, @"\\server\share\data",
                         Path.Combine(root.FullName, "trailing."), Path.Combine(root.FullName, "stream:name") })
                if (DataFolderAccess.CanGrant(path)) throw new InvalidOperationException($"Unexpected grant target: {path}");
            Console.WriteLine("PASS: denied, granted, rechecked, inherited, parent unchanged, new and ineligible data folders");
            return 0;
        }
        finally
        {
            target.SetAccessControl(original);
            root.Delete(true);
        }
    }
}
