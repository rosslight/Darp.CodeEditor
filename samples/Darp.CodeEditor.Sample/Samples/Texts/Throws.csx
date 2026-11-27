// Throws: the run ends, and Output links to the line that threw.
Console.WriteLine("Looking for the archive …");
var archive = Entries.Single(entry => entry.Category == "Archive");
Console.WriteLine(archive.Amount);
