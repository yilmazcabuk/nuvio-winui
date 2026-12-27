using Nuvio.Application.Migration;
using Nuvio.Domain.Migration;
using Nuvio.Infrastructure.Migration;
using Nuvio.Windows.Accounts;
using Nuvio.Windows.Migration;

using var stop = new CancellationTokenSource();
Console.CancelKeyPress += (_, e) => { e.Cancel = true; stop.Cancel(); };
var files = new MigrationWorkspace(DpapiProtector.Protect, DpapiProtector.Unprotect, WindowsCopyGuard.VerifyInput);
var protection = new KotlinDataProtection();
var tool = new ProfileMigration(files, new KotlinProfileCodec(protection));
var sessions = new SessionRecovery(files, protection);
try
{
    switch (args)
    {
        case ["inspect", var source, var number] when int.TryParse(number, out var slot):
            Report(await tool.InspectAsync(source, slot, stop.Token));
            break;
        case ["import", var source, var number, var destination] when int.TryParse(number, out var slot):
            Report(await tool.ImportAsync(source, slot, destination, stop.Token));
            Console.WriteLine("Created an isolated guest profile and protected backup.");
            break;
        case ["export", var workspace, var destination]:
            Report(await tool.ExportAsync(workspace, destination, stop.Token));
            Console.WriteLine("Created a separate Kotlin-format copy.");
            break;
        case ["rollback", var workspace, var destination]:
            await tool.RollbackAsync(workspace, destination, stop.Token);
            Console.WriteLine("Restored the original store bytes to a new directory.");
            break;
        case ["backup-session", var source, var backend, var archive]:
            await sessions.BackupAsync(source, backend, archive, stop.Token);
            Console.WriteLine("Archived one encrypted session separately. Sign in again to use WinUI.");
            break;
        case ["rollback-session", var archive, var backend, var destination]:
            await sessions.RollbackAsync(archive, backend, destination, stop.Token);
            Console.WriteLine("Recovered the encrypted bytes in a new directory. No sign-in restored. Sign in again.");
            break;
        default:
            Console.Error.WriteLine("""
                Use only offline copies. Output directories must be new.
                ProfileMigration inspect <copy> <slot>
                ProfileMigration import <copy> <slot> <workspace>
                ProfileMigration export <workspace> <new-copy>
                ProfileMigration rollback <workspace> <new-copy>
                ProfileMigration backup-session <copy> <backend-url> <new-archive>
                ProfileMigration rollback-session <archive> <backend-url> <new-copy>
                Use only synthetic sessions. Never put a token in the URL. Sign in separately in each client.
                """);
            return 2;
    }
    return 0;
}
catch (MigrationException error) { Console.Error.WriteLine(error.Message); }
catch (OperationCanceledException) { Console.Error.WriteLine("Canceled."); }
catch (Exception)
{
    // Parser, filesystem and protection exceptions can carry paths or private data.
    Console.Error.WriteLine("Could not process this copy. Check permissions, data formats and the Windows user.");
}
return 1;

static void Report(MigrationSummary result) =>
    Console.WriteLine($"Profile {result.Slot}, {result.Stores} stores, {result.Titles} titles, " +
        $"{result.Checkpoints} playback entries, sort {result.Sort}.");
