using System.Net;
using InMemoryAws.Iam;

namespace InMemoryAws;

internal sealed partial class InternalSqsClient
{
    /// <summary>The AWS-managed SQS key, which every account has.</summary>
    internal const string AwsManagedSqsKeyAlias = "alias/aws/sqs";

    /// <summary>
    /// Who is making the request, when it came over HTTP; <see langword="null"/> for the raw
    /// client, which is never subject to a queue's policy.
    /// </summary>
    internal SqsCaller? Caller { get; init; }

    /// <summary>What the request's caller may do; <see langword="null"/> when it is the account's root user (unless the cloud tracks usage), or made no HTTP request.</summary>
    internal CallerAccess? Access { get; init; }

    /// <summary>
    /// Refuses the request when the queue's policy explicitly denies <paramref name="action"/> to
    /// the caller, or when an anonymous caller would need the queue's KMS key.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Only explicit Deny statements are enforced, so a queue with no policy, or one that only
    /// allows, serves every caller as before.
    /// </para>
    /// <para>
    /// An unsigned request is served as the account (it is what <c>CreateSqsClient()</c> sends),
    /// except where the queue's policy grants the action to everyone (<c>"Principal": "*"</c>) and
    /// the request meets that grant's conditions: such a request is the anonymous access the grant
    /// exists for. Anonymous callers cannot use a KMS key, so SQS refuses them on an SSE-KMS queue.
    /// </para>
    /// <para>
    /// A caller the cloud's IAM knows is held to its own policies as well (<see cref="Require"/>).
    /// </para>
    /// </remarks>
    private void Authorize(SqsQueueResource queue, string action, Action<IamRequestContext>? describe = null)
    {
        if (Access is not null)
        {
            Require(action, queue.Arn, queue, describe);
            if (!Access.IsRoot)
            {
                return;
            }
        }

        if (Caller is null
            || ResourcePolicy.Parse(ResourcePolicyKind.Queue, queue.Attributes?.GetValueOrDefault(InternalQueueAttributeName.Policy)) is not { } policy)
        {
            return;
        }

        var account = Caller.AccountId(_cloud);
        var asAccount = new ResourcePolicy.RequestContext(action, queue.Arn, account, Caller.Arn(_cloud), Caller.SourceIp)
        {
            PrincipalKnown = Caller.IsKnownPrincipal
        };
        var anonymous = !Caller.IsSigned
            && policy.GrantsToEveryone(asAccount with { PrincipalAccount = null, PrincipalArn = null });
        var request = anonymous ? asAccount with { PrincipalAccount = null, PrincipalArn = null } : asAccount;

        if (policy.DeniesExplicitly(request))
        {
#pragma warning disable CA1308 // SQS names the action in lower case.
            throw AccessDenied(
                $"User: {(anonymous ? "anonymous" : request.PrincipalArn)} is not authorized to perform: " +
                $"sqs:{action.ToLowerInvariant()} on resource: {queue.Arn} with an explicit deny in a resource-based policy");
#pragma warning restore CA1308
        }

        if (anonymous
            && action is SqsActionName.SendMessage or SqsActionName.ReceiveMessage
            && KmsMasterKeyId(queue) is not null)
        {
            throw AccessDenied(
                "Access to the resource The specified queue does not exist or you do not have access to it. is denied.");
        }
    }

    /// <summary>
    /// Refuses the request unless the policies of a caller the cloud's IAM knows, and that of the
    /// <paramref name="queue"/> it acts on, if any, let it do <paramref name="action"/>.
    /// </summary>
    private void Require(string action, string resource, SqsQueueResource? queue = null, Action<IamRequestContext>? describe = null)
    {
        if (Access is not { } access)
        {
            return;
        }

#pragma warning disable CA1308 // SQS names the action in lower case.
        var name = "sqs:" + action.ToLowerInvariant();
#pragma warning restore CA1308
        var refusal = access.Refusal("sqs:" + action, resource, queue?.Attributes?.GetValueOrDefault(InternalQueueAttributeName.Policy), context =>
        {
            if (queue is not null)
            {
                lock (queue.TagsLock)
                {
                    context.SetResourceTags(queue.Tags ?? []);
                }
            }

            describe?.Invoke(context);
        }, name);
        if (refusal is not null)
        {
            throw AccessDenied(access.Denied(name, resource, refusal));
        }
    }

    /// <summary>The ARN of a queue of this region, or with no <paramref name="name"/> the resource of ListQueues.</summary>
    private string QueueArn(string name = "") => $"arn:aws:sqs:{_region}:{_cloud.CurrentAccountId}:{name}";

    private static AwsServiceException AccessDenied(string message) => new(message)
    {
        ErrorCode = "AccessDenied",
        StatusCode = HttpStatusCode.Forbidden,
    };

    /// <summary>The queue's <c>KmsMasterKeyId</c>, or <see langword="null"/> when it is not SSE-KMS.</summary>
    private static string? KmsMasterKeyId(SqsQueueResource queue) =>
        queue.Attributes?.TryGetValue(InternalQueueAttributeName.KmsMasterKeyId, out var keyId) == true && !string.IsNullOrEmpty(keyId)
            ? keyId
            : null;

    /// <summary>
    /// Fails a send the way SQS does when the queue's KMS key does not exist: SQS resolves the key
    /// only when it encrypts, so <c>SetQueueAttributes</c> accepts any key and the send is refused.
    /// </summary>
    /// <remarks>
    /// The library models no KMS. A key id or key ARN is taken to exist, as are the AWS-managed
    /// aliases (<c>alias/aws/...</c>, including <see cref="AwsManagedSqsKeyAlias"/>); any other alias
    /// exists only when it is listed in <see cref="InMemoryAwsCloud.KmsKeyAliases"/>, or when that is
    /// not set at all.
    /// </remarks>
    private void EnsureKmsKeyExists(SqsQueueResource queue)
    {
        if (_cloud.KmsKeyAliases is not { } knownAliases || KmsMasterKeyId(queue) is not { } keyId)
        {
            return;
        }

        string alias;
        if (keyId.StartsWith("alias/", StringComparison.Ordinal))
        {
            alias = keyId;
        }
        else if (keyId.StartsWith("arn:", StringComparison.Ordinal) && keyId.IndexOf(":alias/", StringComparison.Ordinal) is var at and >= 0)
        {
            alias = keyId[(at + 1)..];
        }
        else
        {
            return;
        }

        if (alias.StartsWith("alias/aws/", StringComparison.Ordinal)
            || knownAliases.Contains(alias)
            || knownAliases.Contains(alias["alias/".Length..]))
        {
            return;
        }

        var aliasArn = keyId.StartsWith("arn:", StringComparison.Ordinal)
            ? keyId
            : $"arn:aws:kms:{queue.Region}:{queue.AccountId}:{keyId}";
        throw new AwsServiceException(
            $"Alias {aliasArn} is not found. (Service: AWSKMS; Status Code: 400; Error Code: NotFoundException; " +
            $"Request ID: {Guid.NewGuid()}; Proxy: null)")
        {
            ErrorCode = "KmsNotFound",
            StatusCode = HttpStatusCode.BadRequest,
        };
    }
}
