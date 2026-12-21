using Walk.Cli;
using Walk.Core;
using Walk.TwinCat;

if (args.Length == 0 || args[0] != "diff")
{
    Console.Error.WriteLine(DiffOptions.Usage);
    return 2;
}

var options = DiffOptions.Parse(args[1..], out var error);
if (options is null)
{
    Console.Error.WriteLine(error);
    Console.Error.WriteLine(DiffOptions.Usage);
    return 2;
}

using var cancellation = new CancellationTokenSource();
Console.CancelKeyPress += (_, eventArgs) =>
{
    eventArgs.Cancel = true;
    cancellation.Cancel();
};

try
{
    var repository = await GitRepository.OpenAsync(options.RepositoryPath, cancellation.Token);
    var reader = new ChangeReader(repository, TwinCatSplitters.All);

    var files = await reader.ReadUncommittedAsync(options.StagedOnly, options.Pathspecs, cancellation.Token);
    var title = $"HEAD -> {(options.StagedOnly ? "staged files" : "working folder")} in {repository.Root}";

    var writer = new ChangeWriter(Console.Out, !Console.IsOutputRedirected);
    writer.WriteSummary(title, files);
    if (!options.SummaryOnly)
    {
        writer.WriteDetails(files);
    }

    return 0;
}
catch (GitException exception)
{
    Console.Error.WriteLine(exception.Message);
    return 1;
}
