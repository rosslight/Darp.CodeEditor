using Darp.CodeEditor.Search;

namespace Darp.CodeEditor.Tests;

/// <summary>Waits for the search bar's search in the tests of search.</summary>
internal static class Searches
{
    /// <summary>
    /// Waits until the bar has the result of its search for the query, its options and the text as they are now, and
    /// checks that it counts <paramref name="count"/>. The count alone could be the result of a search before, such as
    /// for the first letters of a query that a test types: the bar shows it until the next result is in, and keeps it
    /// when the next search fails.
    /// </summary>
    internal static async Task WaitForSearchAsync(SearchBar bar, string count)
    {
        await Wait.UntilAsync(() => !bar.IsSearching);
        bar.SearchFailed.ShouldBeFalse();
        bar.Count.ShouldBe(count);
    }
}
