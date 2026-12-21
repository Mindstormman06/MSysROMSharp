namespace MSysROMSharp;

/// <summary>A load failed in a way the engine would also have rejected.</summary>
public class ResourceLoadException : Exception
{
    public ResourceLoadException(string message) : base(message) { }
    public ResourceLoadException(string message, Exception inner) : base(message, inner) { }
}

/// <summary>The engine would report the file as not found (ares status 5).</summary>
public sealed class ResourceNotFoundException : ResourceLoadException
{
    public string ResourcePath { get; }
    public ResourceNotFoundException(string resourcePath, string where)
        : base($"'{resourcePath}' not found in {where}") => ResourcePath = resourcePath;
}
