namespace ScriptTests.Api.AnyExtensions;

/// <summary>
/// Generic extension methods that apply to a value of any type, for the order of a member list. Scripts cannot declare
/// extension methods, so they import these.
/// </summary>
public static class AnyExtensions
{
    /// <summary>The value as another type.</summary>
    /// <param name="value">The value.</param>
    public static T As<T>(this object value) => (T)value;

    /// <summary>Runs <paramref name="action"/> on the value.</summary>
    /// <param name="value">The value.</param>
    /// <param name="action">The action.</param>
    public static void Let<T>(this T value, Action<T> action) => action(value);

    /// <summary>The value passed through <paramref name="next"/>.</summary>
    /// <param name="value">The value.</param>
    /// <param name="next">The function.</param>
    public static T Pipe<T>(this T value, Func<T, T> next) => next(value);
}

/// <summary>An extension block, as C# 14 declares extension members.</summary>
public static class ReadingExtensions
{
    extension(int reading)
    {
        /// <summary>The reading, limited to a byte.</summary>
        public int ClampToByte() => Math.Clamp(reading, 0, 255);
    }
}
