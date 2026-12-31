namespace InMemoryAws.Tests.AwsEvaluationSuite;

/// <summary>
/// Root causes of the evaluation-suite checks InMemoryAws does not pass yet, as triaged in
/// the fidelity report. Each <see cref="KnownFidelityGapAttribute"/> names one.
/// </summary>
public enum FidelityGap
{
    /// <summary>Validation AWS performs that is deliberately not enforced (the purge and re-create cooldowns).</summary>
    Validation,

    /// <summary>A one-off behavioral difference, kept for compatibility.</summary>
    Other,

    /// <summary>
    /// A queue or topic whose policy grants EventBridge nothing still receives EventBridge's
    /// deliveries, kept deliberately as for SNS: most test setups add no policy. A policy that
    /// denies EventBridge, or admits it only for other rules, is enforced.
    /// </summary>
    EventBridgeUngrantedTargets,

    /// <summary>
    /// A queue whose policy grants SNS nothing (or that has no policy at all) still receives SNS's
    /// deliveries, kept deliberately: most test setups add no policy. A policy that denies SNS, or
    /// admits it only for other topics, is enforced.
    /// </summary>
    SnsUngrantedQueues,

    /// <summary>
    /// <c>aws:SecureTransport</c> is always true, so a policy denying plain HTTP refuses nothing: the
    /// library stands in for the services' HTTPS endpoints even when its server listens on plain HTTP,
    /// and a deny-unless-TLS guardrail (CDK's <c>enforceSSL</c>) must not lock its clients out.
    /// </summary>
    SecureTransport,

    /// <summary>
    /// <c>aws:SourceVpce</c> is not modelled, so a statement conditioned on it is skipped: a request reaches
    /// the cloud through no VPC endpoint, and a deny-unless-from-my-endpoint policy must not lock local
    /// clients out.
    /// </summary>
    SourceVpce,

    /// <summary>
    /// The check's own waits outlast the runner's 60-second budget for an emulator, so it fails
    /// against any emulator, however fast; against AWS it runs with a longer budget.
    /// </summary>
    EmulatorBudget,

    /// <summary>
    /// DynamoDB provisioned throughput, and the ceilings of an on-demand table (<c>OnDemandThroughput</c>),
    /// are reported, never enforced: nothing is throttled.
    /// </summary>
    DynamoDbThroughput,

    /// <summary>DynamoDB requests are not authenticated: SigV4 signatures and missing credentials are not checked.</summary>
    DynamoDbAuthentication,

    /// <summary>A one-off DynamoDB difference: a message's wording, the order of checks, an edge case.</summary>
    DynamoDbDetail,

    /// <summary>
    /// DynamoDB applies each request whole under one lock, so transactions never overlap and never
    /// conflict: no transaction is cancelled for <c>TransactionConflict</c>, and no write racing one
    /// is refused <c>TransactionConflictException</c>.
    /// </summary>
    DynamoDbTransactionConflicts,

    /// <summary>
    /// An S3 object's bytes are held in one array, so an object can't pass about 2 GiB: the 5 GiB
    /// limits of CopyObject and UploadPartCopy can't be reached, nor objects that large stored.
    /// </summary>
    S3ObjectSize,

    /// <summary>
    /// Only IAM and STS apply the policies of the IAM user or session calling them; the other services
    /// do not look at the caller's IAM policies, permissions boundary or session policies yet, so they
    /// refuse nothing for them.
    /// </summary>
    IamEnforcement,
}

/// <summary>
/// Marks an evaluation-suite check that InMemoryAws does not pass yet, so it is skipped and
/// the suite stays green. Set <c>INMEMORYAWS_RUN_KNOWN_GAPS=1</c> to run these tests anyway: a test
/// that then passes means its gap has been fixed and the attribute can be removed.
/// </summary>
[AttributeUsage(AttributeTargets.Method)]
public sealed class KnownFidelityGapAttribute : SkipAttribute
{
    public const string RunKnownGapsVariable = "INMEMORYAWS_RUN_KNOWN_GAPS";

    public KnownFidelityGapAttribute(FidelityGap gap, string detail)
        : base($"Known fidelity gap ({gap}): {detail}")
    {
        Gap = gap;
        Detail = detail;
    }

    public FidelityGap Gap { get; }

    public string Detail { get; }

    public override Task<bool> ShouldSkip(TestRegisteredContext context)
        => Task.FromResult(Environment.GetEnvironmentVariable(RunKnownGapsVariable) is not ("1" or "true"));
}
