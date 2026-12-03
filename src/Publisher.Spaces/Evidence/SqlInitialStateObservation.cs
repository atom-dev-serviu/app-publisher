namespace Publisher.Spaces.Evidence;

// Read-only metadata observation. A limited identity can see an empty catalog
// even if objects exist; that is not accepted as proof of initial emptiness.
public sealed record SqlInitialStateObservation(string DatabaseName, int DatabaseId, bool ReadWrite,
    bool OwnerVisibility, long UserObjects, long UserSchemas, long UserTypes);
