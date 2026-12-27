using Nuvio.Application.Migration;
using Nuvio.Domain.Migration;
using Nuvio.Infrastructure.Migration;
using Nuvio.Windows.Accounts;
using Nuvio.Windows.Migration;

using var stop = new CancellationTokenSource();
Console.CancelKeyPress += (_, e) => { e.Cancel = true; stop.Cancel(); };
var tool = new ProfileMigration(
    new MigrationWorkspace(DpapiProtector.Protect, DpapiProtector.Unprotect), new KotlinProfileCodec(new KotlinDataProtection()));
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
        default:
            Console.Error.WriteLine("""
                Use only offline copies. Output directories must be new.
                ProfileMigration inspect <copy> <slot>
                ProfileMigration import <copy> <slot> <workspace>
                ProfileMigration export <workspace> <new-copy>
                ProfileMigration rollback <workspace> <new-copy>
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
