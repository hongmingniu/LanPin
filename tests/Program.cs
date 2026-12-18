using LanPin;
Console.OutputEncoding = new System.Text.UTF8Encoding(false);
try
{
    using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(240));
    if(!args.Contains("--smart-only"))await TransportTests.Run(deadline.Token);
    await ServerTests.Run(deadline.Token);
    if(args.Contains("--smart-only"))return 0;
    await SelfTest.Run();
    Console.WriteLine(await File.ReadAllTextAsync(Path.Combine(AppContext.BaseDirectory,"self-test-result.txt")));
    return 0;
}
catch(Exception e){Console.Error.WriteLine(e);return 1;}
