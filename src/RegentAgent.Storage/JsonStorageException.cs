namespace RegentAgent.Storage;

public sealed class JsonStorageException : IOException
{
    public JsonStorageException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}
