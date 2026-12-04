namespace RegentAgent.Contracts;

/// <summary>
/// Marks a document whose persisted dictionary key must equal its stable string identity.
/// </summary>
public interface IStorageKeyedDocument
{
    string Id { get; }
}

/// <summary>
/// Marks a keyed document that can read the pre-identity schema by restoring its persisted dictionary key.
/// </summary>
public interface ILegacyStorageKeyedDocument : IStorageKeyedDocument
{
    void RestoreStorageIdentity(string id);
}
