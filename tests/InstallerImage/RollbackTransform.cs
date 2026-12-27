using System.Runtime.InteropServices;

// A test-only transform. The original MSI stays byte-for-byte unchanged. InstallExecute
// applies the script before the deliberate failure, while rollback is still possible.
internal static class RollbackTransform
{
    public const string Failure = "NuvioRehearsalError";

    public static string Create(Package candidate, string scratch)
    {
        string transform = Path.Combine(scratch, "Rollback.mst");
        string copy = Path.Combine(scratch, "scratch.msi");
        var installerType = Type.GetTypeFromProgID("WindowsInstaller.Installer", throwOnError: true)!;
        dynamic installer = Activator.CreateInstance(installerType)!;
        try
        {
            File.Copy(candidate.FilePath, copy);
            dynamic source = installer.OpenDatabase(candidate.FilePath, 0);
            try
            {
                dynamic edited = installer.OpenDatabase(copy, 1);
                try
                {
                    Execute(edited, """
                        CREATE TABLE `CustomAction` (`Action` CHAR(72) NOT NULL, `Type` SHORT NOT NULL,
                            `Source` CHAR(72), `Target` CHAR(255) LOCALIZABLE, `ExtendedType` LONG PRIMARY KEY `Action`)
                        """);
                    Execute(edited, $"""
                        INSERT INTO `CustomAction` (`Action`, `Type`, `Target`) VALUES ('{Failure}', 19, '{Failure}')
                        """);
                    Execute(edited, """
                        INSERT INTO `InstallExecuteSequence` (`Action`, `Sequence`) VALUES ('InstallExecute', 6590)
                        """);
                    Execute(edited, $"""
                        INSERT INTO `InstallExecuteSequence` (`Action`, `Sequence`) VALUES ('{Failure}', 6591)
                        """);
                    edited.GenerateTransform(source, transform);
                    edited.CreateTransformSummaryInfo(source, transform, 0, 0);
                }
                finally { Marshal.FinalReleaseComObject(edited); } // discard uncommitted changes
            }
            finally { Marshal.FinalReleaseComObject(source); }

            // Reopen the scratch copy in a new transaction. Verify the transform in isolation.
            dynamic replay = installer.OpenDatabase(copy, 1);
            try
            {
                replay.ApplyTransform(transform, 0);
                Execute(replay, $"SELECT `Type` FROM `CustomAction` WHERE `Action` = '{Failure}'", 19);
                Require(replay, "InstallExecute", 6590);
                Require(replay, Failure, 6591);
                Require(replay, "InstallFinalize", 6600);
            }
            finally { Marshal.FinalReleaseComObject(replay); }
            Console.WriteLine("Replayed the rollback transform on a private MSI copy.");
            return transform;
        }
        finally
        {
            Marshal.FinalReleaseComObject(installer);
            File.Delete(copy);
        }
    }

    private static void Require(dynamic database, string action, int sequence) =>
        Execute(database, $"SELECT `Sequence` FROM `InstallExecuteSequence` WHERE `Action` = '{action}'", sequence);

    private static void Execute(dynamic database, string sql, int? expected = null)
    {
        dynamic view = database.OpenView(sql.ReplaceLineEndings(" "));
        try
        {
            view.Execute();
            if (expected == null) return;
            dynamic row = view.Fetch() ?? throw new InvalidDataException("Missing rollback action.");
            try
            {
                if (row.IntegerData[1] != expected.Value)
                    throw new InvalidDataException("Unexpected rollback action type or sequence.");
            }
            finally { Marshal.FinalReleaseComObject(row); }
        }
        finally
        {
            view.Close();
            Marshal.FinalReleaseComObject(view);
        }
    }
}
