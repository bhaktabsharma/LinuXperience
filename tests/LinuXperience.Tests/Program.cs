using LinuXperience.Tests;

// Exit codes (see TestExit and documentation/TESTING.md): 0 only when tests were discovered, at least one passed and none failed.
if (!RunOptions.TryParse(args, out var options, out var usageError))
{
    Console.Error.WriteLine(usageError);
    Console.Error.WriteLine(RunOptions.Usage);
    return TestExit.UsageError;
}

var runner = T.Default;
runner.ListOnly = options.ListOnly;
runner.Label = options.Label;
runner.MaxSkipped = options.MaxSkipped;

try
{
    SuiteRegistry.RunAll(runner);
    return runner.Complete(options);
}
catch (Exception ex)
{
    // A fault in the runner itself must still be a documented, non-zero outcome and never a pass.
    Console.Error.WriteLine("The test runner itself failed: " + ex);
    return TestExit.Failed;
}
