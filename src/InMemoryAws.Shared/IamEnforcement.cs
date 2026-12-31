namespace InMemoryAws;

/// <summary>
/// How far a cloud holds requests to IAM (<see cref="InMemoryAwsCloud.IamEnforcement"/>).
/// </summary>
/// <remarks>
/// Whatever the level, an explicit <c>Deny</c> in the policy of a queue, topic, event bus, table or bucket
/// refuses the requests it applies to, and credentials the cloud issued must be right: a wrong signature, a
/// deleted key or an expired session is refused.
/// </remarks>
public enum IamEnforcement
{
    /// <summary>
    /// Policies refuse nothing. Credentials the cloud issued say who is calling (<c>GetCallerIdentity</c>, a
    /// message's <c>SenderId</c>), and any others act as the account's root user.
    /// </summary>
    Off,

    /// <summary>
    /// As <see cref="Off"/>, but what <see cref="Strict"/> would refuse is recorded in
    /// <see cref="InMemoryAwsCloud.IamAudit"/>.
    /// </summary>
    Audit,

    /// <summary>
    /// As on AWS: a user or session may do only what its policies and those of the resource allow, an access
    /// key the cloud doesn't know is refused, a service delivers to a queue or topic only if its policy says so,
    /// and the principals and service roles a request names must exist. Requests that aren't signed (those of the
    /// <c>Create...Client()</c> methods given no credentials) still act as the account's root user, as do those
    /// signed with a key in <see cref="InMemoryAwsCloud.SecretAccessKeys"/> or with the account's id as the key.
    /// </summary>
    Strict,
}
