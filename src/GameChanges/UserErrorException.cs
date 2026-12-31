namespace GameChanges;

/// <summary>A problem the person can fix. The command prints the message without a stack trace.</summary>
internal sealed class UserErrorException(string message) : Exception(message);
