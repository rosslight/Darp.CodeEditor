// Calls an API that the app bans for its scripts: the editor marks the call, and the script doesn't run.
void Wait() => Thread.Sleep(1000);

Wait();
Console.WriteLine("Waited a second.");
