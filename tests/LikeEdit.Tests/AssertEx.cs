namespace LikeEdit.Tests;
public static class AssertEx
{
    public static void True(bool value, string message = "Expected true") { if (!value) throw new InvalidOperationException(message); }
    public static void False(bool value, string message = "Expected false") => True(!value, message);
    public static void Equal<T>(T expected, T actual, string message = "") { if (!EqualityComparer<T>.Default.Equals(expected, actual)) throw new InvalidOperationException($"{message} Expected: {expected}; actual: {actual}"); }
    public static T Throws<T>(Action action) where T : Exception { try { action(); } catch (T ex) { return ex; } throw new InvalidOperationException($"Expected {typeof(T).Name}"); }
}
