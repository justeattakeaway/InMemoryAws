using System.Text.Json.Nodes;
using Amazon.Runtime;
using Amazon.S3;
using Amazon.S3.Model;

namespace InMemoryAws.Tests.AwsEvaluationSuite;

/// <summary>
/// What the <c>s3-pab-*</c> ports share: the four block flags (<c>_FLAGS</c>), <c>_pab</c> and
/// <c>_put_pab</c>, <c>_all_users_permissions</c>, <c>_outcome</c>, the fresh one-attempt anonymous
/// client (<c>_anon</c>), and the public and account-scoped read policies.
/// </summary>
public static partial class S3Fidelity
{
    /// <summary><c>_FLAGS</c>: the four Block Public Access members, in member order.</summary>
    public static readonly string[] PabFlags = ["BlockPublicAcls", "IgnorePublicAcls", "BlockPublicPolicy", "RestrictPublicBuckets"];

    /// <summary>What <see cref="Outcome"/> returns when the call succeeds.</summary>
    public const string Ok = "OK";

    /// <summary>
    /// <c>_pab(s3, bucket)</c>: the bucket's PublicAccessBlockConfiguration document exactly as returned,
    /// as a dictionary holding only the members the answer carried, in member order.
    /// </summary>
    public static async Task<Dictionary<string, object?>> PabDocument(IAmazonS3 s3, string bucket)
    {
        ArgumentNullException.ThrowIfNull(s3);
        var config = (await s3.GetPublicAccessBlockAsync(new GetPublicAccessBlockRequest { BucketName = bucket })).PublicAccessBlockConfiguration;
        var document = new Dictionary<string, object?>(StringComparer.Ordinal);
        foreach (var (name, value) in PabMembers(config))
        {
            if (value is { } flag)
            {
                document[name] = flag;
            }
        }

        return document;
    }

    /// <summary>A Block Public Access document of the four members with the given values, for comparisons.</summary>
    public static Dictionary<string, object?> PabDict(bool acls, bool ignoreAcls, bool policy, bool restrict) => new(StringComparer.Ordinal)
    {
        ["BlockPublicAcls"] = acls,
        ["IgnorePublicAcls"] = ignoreAcls,
        ["BlockPublicPolicy"] = policy,
        ["RestrictPublicBuckets"] = restrict,
    };

    /// <summary>Python's <c>==</c> on two <see cref="PabDocument"/> dictionaries.</summary>
    public static bool SamePab(IReadOnlyDictionary<string, object?> a, IReadOnlyDictionary<string, object?> b)
    {
        ArgumentNullException.ThrowIfNull(a);
        ArgumentNullException.ThrowIfNull(b);
        return a.Count == b.Count && a.All(p => b.TryGetValue(p.Key, out var v) && Equals(v, p.Value));
    }

    /// <summary><c>[f for f in _FLAGS if d.get(f) is not True]</c>: the members a document doesn't set True.</summary>
    public static List<string> NotBlocked(IReadOnlyDictionary<string, object?> document)
    {
        ArgumentNullException.ThrowIfNull(document);
        return [.. PabFlags.Where(f => !(document.TryGetValue(f, out var v) && v is true))];
    }

    /// <summary>
    /// <c>_put_pab(s3, bucket, **flags)</c>: PutPublicAccessBlock with a document carrying exactly the
    /// members given (a null member is left out).
    /// </summary>
    public static Task PutPab(IAmazonS3 s3, string bucket, bool? acls = null, bool? ignoreAcls = null, bool? policy = null, bool? restrict = null)
    {
        ArgumentNullException.ThrowIfNull(s3);
        return s3.PutPublicAccessBlockAsync(new PutPublicAccessBlockRequest
        {
            BucketName = bucket,
            PublicAccessBlockConfiguration = new PublicAccessBlockConfiguration
            {
                BlockPublicAcls = acls,
                IgnorePublicAcls = ignoreAcls,
                BlockPublicPolicy = policy,
                RestrictPublicBuckets = restrict,
            },
        });
    }

    /// <summary>
    /// <c>_set_ownership(s3, bucket, value, ExpectedBucketOwner=expectedBucketOwner)</c>: PutBucketOwnershipControls
    /// with the one-rule document, guarded by the expected bucket owner.
    /// </summary>
    public static Task PutOwnership(IAmazonS3 s3, string bucket, string value, string expectedBucketOwner)
    {
        ArgumentNullException.ThrowIfNull(s3);
        return s3.PutBucketOwnershipControlsAsync(new PutBucketOwnershipControlsRequest
        {
            BucketName = bucket,
            ExpectedBucketOwner = expectedBucketOwner,
            OwnershipControls = new OwnershipControls { Rules = [new OwnershipControlsRule { ObjectOwnership = new ObjectOwnership(value) }] },
        });
    }

    /// <summary><c>_grants(s3.get_object_acl(Bucket=bucket, Key=key))</c>.</summary>
    public static async Task<List<(string Who, string? Permission)>> LabelledObjectGrants(IAmazonS3 s3, string bucket, string key)
    {
        var acl = await ObjectAcl(s3, bucket, key);
        return LabelledGrants(acl.Owner, acl.Grants);
    }

    /// <summary><c>_all_users_permissions(acl)</c>: the permissions an ACL grants the AllUsers group, sorted.</summary>
    public static List<string?> AllUsersPermissions(IEnumerable<S3Grant>? grants) =>
        [.. (grants ?? []).Where(g => g.Grantee?.URI == AllUsers).Select(g => g.Permission?.Value).Order(StringComparer.Ordinal)];

    /// <summary><c>_outcome(fn)</c>: <see cref="Ok"/> when the call succeeds, else the error code it raised.</summary>
    public static async Task<string> Outcome(Func<Task> call)
    {
        ArgumentNullException.ThrowIfNull(call);
        return await FidelityContext.CaptureError(call) is { } error ? error.Code ?? "None" : Ok;
    }

    /// <summary>
    /// <c>_poll(probe, predicate, timeout_s=..., description=...)</c>: the first probe result that
    /// satisfies <paramref name="done"/>, polling every <paramref name="intervalSeconds"/>; fails naming
    /// the last result at the deadline.
    /// </summary>
    public static Task<T> PollFor<T>(Func<Task<T>> probe, Func<T, bool> done, string description, double timeoutSeconds = 120.0, double intervalSeconds = 3.0) =>
        PollUntil(
            probe,
            done,
            TimeSpan.FromSeconds(timeoutSeconds),
            TimeSpan.FromSeconds(intervalSeconds),
            last => $"{description} not met within {timeoutSeconds:0.0}s. Last result: {Py.Repr(last)}");

    /// <summary>
    /// <c>_anon(ctx)</c>: a fresh unsigned S3 client (botocore <c>UNSIGNED</c>, one attempt), sending
    /// <paramref name="referer"/> as its <c>Referer</c> header when one is given.
    /// </summary>
    public static AmazonS3Client AnonymousProbe(FidelityContext ctx, string? referer = null)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        var client = ctx.S3Client(unsigned: true, maxAttempts: 1, fresh: true);
        if (referer is not null)
        {
            client.BeforeRequestEvent += (_, e) =>
            {
                if (e is WebServiceRequestEventArgs request)
                {
                    request.Headers["Referer"] = referer;
                }
            };
        }

        return client;
    }

    /// <summary>
    /// <c>_public_read_policy(bucket[, referer])</c>: <c>s3:GetObject</c> on every object to every principal
    /// (public by S3's definition), conditioned on <c>aws:Referer</c> when <paramref name="referer"/> is given.
    /// </summary>
    public static JsonObject PublicReadPolicy(string bucket, string? referer = null)
    {
        var statement = new JsonObject
        {
            ["Sid"] = "PublicRead",
            ["Effect"] = "Allow",
            ["Principal"] = "*",
            ["Action"] = "s3:GetObject",
            ["Resource"] = $"arn:aws:s3:::{bucket}/*",
        };
        if (referer is not null)
        {
            statement["Condition"] = new JsonObject { ["StringEquals"] = new JsonObject { ["aws:Referer"] = referer } };
        }

        return new JsonObject { ["Version"] = "2012-10-17", ["Statement"] = new JsonArray(statement) };
    }

    /// <summary><c>_account_read_policy(bucket, account)</c>: <c>s3:GetObject</c> to the owning account only (not public).</summary>
    public static JsonObject AccountReadPolicy(string bucket, string account) => new()
    {
        ["Version"] = "2012-10-17",
        ["Statement"] = new JsonArray(new JsonObject
        {
            ["Sid"] = "AccountRead",
            ["Effect"] = "Allow",
            ["Principal"] = new JsonObject { ["AWS"] = $"arn:aws:iam::{account}:root" },
            ["Action"] = "s3:GetObject",
            ["Resource"] = $"arn:aws:s3:::{bucket}/*",
        }),
    };

    /// <summary>
    /// The message S3 refuses a public policy with while Block Public Access blocks public policies.
    /// </summary>
    public static string PublicPolicyRefusal(FidelityContext ctx, string bucket)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        return $"User: {ctx.CallerArn} is not authorized to perform: s3:PutBucketPolicy on resource: \"arn:aws:s3:::{bucket}\" " +
            "because public policies are prevented by the BlockPublicPolicy setting in S3 Block Public Access.";
    }

    /// <summary>The message S3 refuses a request with when a resource-based policy explicitly denies it.</summary>
    public static string ExplicitDenyRefusal(FidelityContext ctx, string action, string resource)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        return $"User: {ctx.CallerArn} is not authorized to perform: s3:{action} on resource: \"{resource}\" " +
            "with an explicit deny in a resource-based policy";
    }

    /// <summary><c>_when_block_lifted(call)</c>: call(), retrying only the AccessDenied a just-lifted BlockPublicAcls can still answer.</summary>
    public static async Task<T> WhenBlockLifted<T>(Func<Task<T>> call, double timeoutSeconds = 60.0)
        where T : class
    {
        ArgumentNullException.ThrowIfNull(call);
        var clock = FidelityTime.StartNew();
        while (true)
        {
            var (response, error) = await FidelityContext.Capture(call);
            if (error is null)
            {
                return response!;
            }

            if (error.Code != "AccessDenied" || clock.Elapsed.TotalSeconds > timeoutSeconds)
            {
                throw error.Exception;
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(3));
        }
    }

    private static IEnumerable<(string Name, bool? Value)> PabMembers(PublicAccessBlockConfiguration? config)
    {
        yield return ("BlockPublicAcls", config?.BlockPublicAcls);
        yield return ("IgnorePublicAcls", config?.IgnorePublicAcls);
        yield return ("BlockPublicPolicy", config?.BlockPublicPolicy);
        yield return ("RestrictPublicBuckets", config?.RestrictPublicBuckets);
    }
}
