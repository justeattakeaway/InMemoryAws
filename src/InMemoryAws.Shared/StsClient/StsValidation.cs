namespace InMemoryAws.Http;

/// <summary>How STS words a request that breaks its model's constraints (<c>ValidationError</c>).</summary>
internal static class StsValidation
{
    public static string Missing(string path) => AwsValidation.Missing(path);

    /// <summary>A clause with the value it refuses, but for the secret ones. A delete character reads as one that can't be shown.</summary>
    public static string Clause(string value, string path, string requirement) =>
        path is "webIdentityToken" or "sAMLAssertion"
            ? $"Value at '{path}' failed to satisfy constraint: {requirement}"
            : AwsValidation.Clause(value.Replace('\u007F', '\uFFFD'), path, requirement);

    public static void ThrowIfAny(List<string> violations)
    {
        if (violations.Count > 0)
        {
            throw new AwsServiceException(AwsValidation.Envelope(violations)) { ErrorCode = "ValidationError" };
        }
    }
}
