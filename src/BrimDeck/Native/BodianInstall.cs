using System.ComponentModel;
using System.IO;
using Microsoft.Win32;

namespace BrimDeck.Native;

// Bodian Music's installer records itself as "波点音乐 <version>" in the 32-bit uninstall entries, with bodian_pc.exe as its
// DisplayIcon (measured on 1.1.7); the folder is chosen at install time, so the default folder is only a fallback.
internal static class BodianInstall
{
    private static readonly string[] Executables = ["bodian_pc.exe"];
    private static readonly string[] NameMatches = ["波点音乐"];
    private static readonly string[] CommonFolders = ["bodian"];

    public static string? FindExecutable()
    {
        try
        {
            foreach (var (hive, view) in new[] { (RegistryHive.CurrentUser, RegistryView.Default), (RegistryHive.LocalMachine, RegistryView.Registry32), (RegistryHive.LocalMachine, RegistryView.Registry64) })
            {
                using var root = RegistryKey.OpenBaseKey(hive, view);
                if (PlayerInstall.FromUninstall(root, NameMatches, Executables) is { } listed) return listed;
            }
            if (PlayerInstall.Running(Executables) is { } running) return running;
            return PlayerInstall.FromCommonFolders(CommonFolders, Executables);
        }
        catch (Exception ex) when (ex is System.Security.SecurityException or UnauthorizedAccessException or IOException or InvalidOperationException or Win32Exception)
        {
            return null;
        }
    }
}
