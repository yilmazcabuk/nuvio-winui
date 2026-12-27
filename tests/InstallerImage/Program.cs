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
    default:
        throw new ArgumentException("Pass the x64 Nuvio MSI path with optional --checksum or --verify-checksum.");
}
