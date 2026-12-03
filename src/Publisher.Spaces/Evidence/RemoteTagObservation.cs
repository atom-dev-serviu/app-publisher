namespace Publisher.Spaces.Evidence;

// Raw external evidence, not an accepted semantic version or a verified commit.
// PeeledObjectId is supplied by Git only when a ref points to an annotated tag.
public readonly record struct RemoteTagObservation(string Name, string ObjectId, string? PeeledObjectId);
