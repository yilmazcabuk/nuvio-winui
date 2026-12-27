using Nuvio.Windows.Updates;

switch (args)
{
    case ["--isolated-tray", var image, var owner]:
        IsolatedActivation.Run(image, ProbeMode.Tray, Path.GetFullPath(owner));
        break;
    case ["--isolated-tray", var image]:
        IsolatedActivation.Run(image, ProbeMode.Tray);
        break;
    case ["--isolated-recovery", var image]:
        IsolatedActivation.Run(image, ProbeMode.Recovery);
        break;
    case ["--isolated-activation", var image]:
        IsolatedActivation.Run(image, ProbeMode.Activation);
        break;
    case ["--private-desktop", var id]:
        IsolatedActivation.Verify(id);
        break;
    case ["--activation-verb", var id, var handler, var ticket]:
        IsolatedActivation.Dispatch(id, handler, ticket);
        break;
    case ["--signed", var launcher, var msi]:
        var signed = Package.ReadImage(msi);
        if (!WindowsUpdateInstaller.SamePublisher(Path.GetFullPath(launcher), signed.FilePath))
            throw new InvalidDataException("The updater could not confirm a trusted matching publisher.");
        signed.Checksum(write: true);
        break;
    case ["--hosted-ci", var current, .. var upgrades] when upgrades.Length <= 1:
        Rehearsal.Run(current, null, upgrades.SingleOrDefault());
        break;
    case ["--disposable-vm", var legacyPath, var current, var next]:
        Rehearsal.Run(current, legacyPath, next);
        break;
    case [var msi]:
        Package.ReadImage(msi);
        break;
    case ["--checksum", var msi]:
        Package.ReadImage(msi).Checksum(write: true);
        break;
    case ["--verify-checksum", var msi]:
        Package.ReadImage(msi).Checksum(write: false);
        break;
    case ["--preflight", var msi, .. var legacy] when legacy.Length <= 1:
        var package = Package.ReadImage(msi);
        package.Checksum(write: false);
        await OfflineUpdate.VerifyAsync(package);
        if (legacy.Length == 1)
            Console.WriteLine($"Verified Kotlin recovery image {Package.ReadLegacy(legacy[0]).Release}.");
        var scratch = Directory.CreateTempSubdirectory("NuvioInstaller-");
        File.Delete(RollbackTransform.Create(package, scratch.FullName));
        var pending = Rehearsal.SeedPendingChanges(scratch.FullName, scratch.FullName);
        foreach (var path in pending.Keys) File.Delete(path);
        scratch.Delete();
        Console.WriteLine("Verified synthetic Kotlin edits and the Windows-protected queue in scratch storage.");
        break;
    default:
        throw new ArgumentException("Pass the x64 Nuvio MSI path. See docs/windows-installer.md for rehearsal commands.");
}
