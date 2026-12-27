switch (args)
{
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
        if (legacy.Length == 1)
            Console.WriteLine($"Verified Kotlin recovery image {Package.ReadLegacy(legacy[0]).Release}.");
        var scratch = Directory.CreateTempSubdirectory("NuvioInstaller-");
        File.Delete(RollbackTransform.Create(package, scratch.FullName));
        scratch.Delete();
        break;
    default:
        throw new ArgumentException("Pass the x64 Nuvio MSI path with optional --checksum or --verify-checksum.");
}
