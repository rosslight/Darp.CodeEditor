// Talks to the app: asks you a question, then reports its progress.
string? name = await AskAsync("What's your name?");
if (string.IsNullOrEmpty(name))
{
    Console.WriteLine("No answer.");
    return;
}
for (int step = 1; step <= 3; step++)
{
    await NotifyAsync($"step {step} of 3");
    await Task.Delay(500, Stop);
}
Console.WriteLine($"Hello, {name}!");
