await using Stream input = Console.OpenStandardInput();
await using Stream output = Console.OpenStandardOutput();
return await new FileServer(Directory.GetCurrentDirectory()).Run(new FileChannel(input, output)) ? 0 : 1;
