namespace DecisionsGen.Core;

/// <summary>The spec or template can't produce a valid element. The message is meant for the person running the tool.</summary>
public sealed class SpecException(string message) : Exception(message);
