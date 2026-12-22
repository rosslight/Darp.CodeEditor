// Reads a stream of the app: the entries it books, as it books them. Leaving the loop ends the stream.
int total = 0;
await foreach (Entry entry in ReadBookingsAsync())
{
    total += entry.Amount;
    Report(entry.Category, entry.Amount);
    if (total > 100)
        break;
}
Report("Total", total);
