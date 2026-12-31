// Translated from behavioral/iam/check_deny_not_principal_levels_in_queue_and_bucket_policies.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Amazon.IdentityManagement;
using Amazon.IdentityManagement.Model;
using Amazon.Runtime;
using Amazon.S3;
using Amazon.S3.Model;
using Amazon.SQS;
using Amazon.SQS.Model;
using Amazon.SecurityToken.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.IamFidelity;
using IamTag = Amazon.IdentityManagement.Model.Tag;
using S3Tag = Amazon.S3.Model.Tag;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Iam;

/// <summary>iam.deny-not-principal-levels-in-queue-and-bucket-policies</summary>
[Category("AwsEvaluationSuite")]
public sealed class DenyNotPrincipalLevelsInQueueAndBucketPolicies
{
    private const string Check = "deny-not-principal-levels-in-queue-and-bucket-policies";

    private const int PaceS = 2;
    private const int Streak = 3;
    private const double WaitS = 180.0;
    private static readonly HashSet<string> RetryCodes = new()
    {
        "InvalidClientTokenId",
        "InvalidAccessKeyId",
        "ExpiredToken",
    };
    private const string Key = "data.txt";
    private const string Session = "sim2real-behav-notprincipal";

    // Each version of the queue and bucket policies: the levels its Deny + NotPrincipal names
    // (None: no Deny statement), and whether the role session and the IAM user are then allowed by
    // SQS and by S3. SQS exempts a caller only when the account is named too; S3 exempts a session
    // whose role and session are named, and a user named alone.
    private static readonly (string Label, string[]? Levels, Dictionary<string, (bool BySqs, bool ByS3)> Allowed)[] Versions =
    [
        ("none", null, new() { ["session"] = (true, true), ["user"] = (true, true) }),
        ("account+role", ["account", "role"], new() { ["session"] = (false, false), ["user"] = (false, false) }),
        ("account+session", ["account", "session"], new() { ["session"] = (false, false), ["user"] = (false, false) }),
        ("role+session", ["role", "session"], new() { ["session"] = (false, true), ["user"] = (false, false) }),
        ("session", ["session"], new() { ["session"] = (false, false), ["user"] = (false, false) }),
        ("account+role+session", ["account", "role", "session"], new() { ["session"] = (true, true), ["user"] = (false, false) }),
        ("user", ["user"], new() { ["session"] = (false, false), ["user"] = (false, true) }),
        ("account+user", ["account", "user"], new() { ["session"] = (false, false), ["user"] = (true, true) }),
    ];

    // AWS may append where to read a denial's full authorization details; the decision's own wording
    // ends before that suffix, which carries a per-request id.
    private static readonly Regex Details = new Regex(@"\. Go to https://\S+ for complete details, or call the GetRequestAuthorizationDetails API with the following authorization id: \S+$", RegexOptions.CultureInvariant);

    /// <summary>
    /// A Deny with NotPrincipal exempts a caller from a queue policy only when it also names the caller's
    /// account, but from a bucket policy when it names a session with its role, or a user alone, so the
    /// same NotPrincipal list denies on SQS what S3 allows. Reference:
    /// https://docs.aws.amazon.com/IAM/latest/UserGuide/reference_policies_elements_notprincipal.html
    /// </summary>
    [Test]
    [DisplayName("iam.deny-not-principal-levels-in-queue-and-bucket-policies")]
    [KnownFidelityGap(FidelityGap.IamEnforcement, "SQS and S3 do not apply the caller's IAM policies: nor does a queue or bucket policy's Deny see the role, session or user calling")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var account = ctx.Account;
        var iam = ctx.Iam;
        var sqs = ctx.Sqs;
        var s3 = ctx.S3;

        var queueName = FidelityContext.UniqueName("sim2real-behav-notprincipal-");
        string url = (await Paced(() => sqs.CreateQueueAsync(new CreateQueueRequest
        {
            QueueName = queueName,
            Tags = new Dictionary<string, string> { ["sim2real"] = Check },
        }))).QueueUrl;
        ctx.OnCleanup(Teardown(
            () => Paced(() => sqs.DeleteQueueAsync(new DeleteQueueRequest { QueueUrl = url })),
            "AWS.SimpleQueueService.NonExistentQueue"));
        var queueArn = $"arn:aws:sqs:{ctx.Region}:{account}:{queueName}";

        var bucket = FidelityContext.UniqueName("sim2real-behav-notprincipal-");
        await MakeBucket(ctx, s3, bucket);

        foreach (var key in new[] { Key, "marker-0", "marker-1" })
        {
            await Paced(() => s3.PutObjectAsync(new PutObjectRequest
            {
                BucketName = bucket,
                Key = key,
                InputStream = new MemoryStream("not-principal"u8.ToArray()),
            }));
        }

        JsonNode? allow = new JsonObject
        {
            ["Version"] = "2012-10-17",
            ["Statement"] = new JsonArray(
                new JsonObject
                {
                    ["Effect"] = "Allow",
                    ["Action"] = new JsonArray("sqs:GetQueueAttributes", "sqs:ListQueueTags", "sqs:ListDeadLetterSourceQueues"),
                    ["Resource"] = queueArn,
                },
                new JsonObject { ["Effect"] = "Allow", ["Action"] = "s3:GetObject", ["Resource"] = $"arn:aws:s3:::{bucket}/*" }),
        };
        var (roleName, roleArn) = await MakeRole(ctx, iam, account, allow?.DeepClone());
        var sessionArn = $"arn:aws:sts::{account}:assumed-role/{roleName}/{Session}";
        var (userArn, userCreds) = await MakeUser(ctx, iam, allow?.DeepClone());
        var sessionCreds = await Assume(ctx, roleArn);
        var callers = new Dictionary<string, (string Arn, AmazonSQSClient Sqs, AmazonS3Client S3)>
        {
            ["session"] = (sessionArn, ctx.Client(credentials: sessionCreds), ctx.S3Client(credentials: sessionCreds)),
            ["user"] = (userArn, ctx.Client(credentials: userCreds), ctx.S3Client(credentials: userCreds)),
        };
        var names = new Dictionary<string, string>
        {
            ["account"] = $"arn:aws:iam::{account}:root",
            ["role"] = roleArn,
            ["session"] = sessionArn,
            ["user"] = userArn,
        };

        // Both principals' identity policies in effect before any policy version is read.
        foreach (var (who, (_, q, b)) in callers)
        {
            await Await(ctx, async () => await Send(q, url) == ("OK", null), $"{who} GetQueueAttributes allowed");
            await Await(ctx, async () => await Read(b, bucket, Key) == ("OK", null), $"{who} GetObject allowed");
        }

        var observed = new Dictionary<(string Label, string Who, string Service), (string, string?)>();

        foreach (var (n, (label, levels, _)) in (Versions.Select((x, i) => (i, x))))
        {
            var flip = n % 2;
            var (queueDoc, bucketDoc) = Documents(levels, names, queueArn, bucket, roleArn, flip);
            await Paced(() => sqs.SetQueueAttributesAsync(new SetQueueAttributesRequest
            {
                QueueUrl = url,
                Attributes = new Dictionary<string, string> { ["Policy"] = Dumps(queueDoc) },
            }));
            await Paced(() => s3.PutBucketPolicyAsync(new PutBucketPolicyRequest { BucketName = bucket, Policy = Dumps(bucketDoc) }));
            var (_, sq, sb) = callers["session"];
            await AwaitVersion(ctx, sq, sb, url, bucket, flip, label);
            foreach (var (who, (_, q, b)) in callers)
            {
                observed[(label, who, "sqs")] = await Settled(ctx, () => Send(q, url));
                observed[(label, who, "s3")] = await Settled(ctx, () => Read(b, bucket, Key));
            }
        }

        var want = new Dictionary<(string Label, string Who, string Service), (string, string?)>();

        foreach (var (label, _, allowed) in Versions)
        {
            foreach (var (who, (arn, _, _)) in callers)
            {
                var (bySqs, byS3) = allowed[who];
                want[(label, who, "sqs")] = bySqs ? ("OK", null) : ("AccessDenied", SqsDenied(arn, queueArn));
                want[(label, who, "s3")] = byS3 ? ("OK", null) : ("AccessDenied", S3Denied(arn, bucket));
            }
        }

        var differ = want.Keys.Where(k => observed[k] != want[k]).Order().ToList();
        // Only the mismatches, each as allowed or the refusal's wording with the ARNs abbreviated.
        var abbreviations = callers.ToDictionary(c => c.Value.Arn, c => $"<{c.Key}>");
        abbreviations[queueArn] = "<queue>";
        abbreviations[$"arn:aws:s3:::{bucket}"] = "<bucket>";
        Ensure(differ.Count == 0, string.Join("; ", (differ.Select(k => $"{k.Label}/{k.Who}/{k.Service}: got {Short(observed[k], abbreviations)}"))));
    }

    /// <summary>
    /// A denial message without the per-request authorization-details suffix.
    /// </summary>
    private static string? Plain(string? message)
    {
        return !string.IsNullOrEmpty(message) ? Details.Replace(message, "") : message;
    }

    /// <summary>
    /// An outcome as "allowed", or its code and message with the named ARNs abbreviated.
    /// </summary>
    private static string Short((string, string?) outcome, Dictionary<string, string> abbreviations)
    {
        if (outcome == ("OK", null))
        {
            return "allowed";
        }

        var text = $"{outcome.Item1} {Py.Str(outcome.Item2)}";

        foreach (var (arn, shortValue) in abbreviations)
        {
            text = text.Replace(arn, shortValue, StringComparison.Ordinal);
        }

        return text;
    }

    /// <summary>
    /// The queue and bucket policies of one version, its Deny + NotPrincipal and a sentinel. The sentinel
    /// Deny on the role alternates between two reads, to show the version took effect.
    /// </summary>
    private static (JsonNode?, JsonNode?) Documents(string[]? levels, Dictionary<string, string> names, string queueArn, string bucket, string roleArn, int flip)
    {
        var queueMarker = flip == 0 ? "sqs:ListQueueTags" : "sqs:ListDeadLetterSourceQueues";
        List<JsonNode?> queue = 
        [
            new JsonObject
            {
                ["Sid"] = "Sentinel",
                ["Effect"] = "Deny",
                ["Principal"] = new JsonObject { ["AWS"] = roleArn },
                ["Action"] = queueMarker,
                ["Resource"] = queueArn,
            },
        ];
        List<JsonNode?> objects = 
        [
            new JsonObject
            {
                ["Sid"] = "Sentinel",
                ["Effect"] = "Deny",
                ["Principal"] = new JsonObject { ["AWS"] = roleArn },
                ["Action"] = "s3:GetObject",
                ["Resource"] = $"arn:aws:s3:::{bucket}/marker-{flip}",
            },
        ];

        if (levels is not null)
        {
            JsonNode? exempt = new JsonObject { ["AWS"] = ToJson(levels.Select(level => names[level]).ToList()) };
            queue.Add(new JsonObject
            {
                ["Sid"] = "Subject",
                ["Effect"] = "Deny",
                ["NotPrincipal"] = exempt?.DeepClone(),
                ["Action"] = "sqs:GetQueueAttributes",
                ["Resource"] = queueArn,
            });
            objects.Add(new JsonObject
            {
                ["Sid"] = "Subject",
                ["Effect"] = "Deny",
                ["NotPrincipal"] = exempt?.DeepClone(),
                ["Action"] = "s3:GetObject",
                ["Resource"] = $"arn:aws:s3:::{bucket}/{Key}",
            });
        }

        return (new JsonObject { ["Version"] = "2012-10-17", ["Statement"] = ToJson(queue) }, new JsonObject
        {
            ["Version"] = "2012-10-17",
            ["Statement"] = ToJson(objects),
        });
    }

    private static string? SqsDenied(string callerArn, string queueArn)
    {
        return $"User: {callerArn} is not authorized to perform: sqs:getqueueattributes on resource: {queueArn} with an explicit deny in a resource-based policy";
    }

    private static string? S3Denied(string callerArn, string bucket)
    {
        return $"User: {callerArn} is not authorized to perform: s3:GetObject on resource: \"arn:aws:s3:::{bucket}/{Key}\" with an explicit deny in a resource-based policy";
    }

    /// <summary>
    /// A mutating call, spaced from the previous one.
    /// </summary>
    private static async Task<T> Paced<T>(Func<Task<T>> call)
    {
        await FidelityTime.Delay(TimeSpan.FromSeconds(PaceS));
        return await call();
    }

    private static double Deadline(FidelityContext ctx, double capS)
    {
        double? left = ctx.TimeLeftSeconds;
        var span = left is null ? capS : Math.Max(1.0, Math.Min(capS, left!.Value - 10.0));
        return FidelityTime.Monotonic() + span;
    }

    private static async Task<(string, string?)> Outcome(Func<Task> fn)
    {
        try
        {
            await fn();
        }
        catch (AmazonServiceException exc)
        {
            var err = exc;
            return (err.ErrorCode, Plain(err.Message));
        }

        return ("OK", null);
    }

    /// <summary>
    /// GetQueueAttributes, the queue action the Deny statement covers.
    /// </summary>
    private static async Task<(string, string?)> Send(AmazonSQSClient client, string url)
    {
        return await Outcome(() => client.GetQueueAttributesAsync(new GetQueueAttributesRequest { QueueUrl = url, AttributeNames = ["QueueArn"] }));
    }

    private static async Task<(string, string?)> Read(AmazonS3Client client, string bucket, string key)
    {
        return await Outcome(() => S3Fidelity.GetBytes(client, bucket, key));
    }

    private static async Task Await(FidelityContext ctx, Func<Task<bool>> ready, string what)
    {
        var end = Deadline(ctx, WaitS);

        while (!(await ready()))
        {
            if (FidelityTime.Monotonic() >= end)
            {
                throw Fail($"{what}: not reached within {WaitS}s");
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(2));
        }
    }

    /// <summary>
    /// The outcome `probe` gives on several consecutive reads; fresh-credential codes repeat.
    /// </summary>
    private static async Task<(string, string?)> Settled(FidelityContext ctx, Func<Task<(string, string?)>> probe)
    {
        var end = Deadline(ctx, WaitS);
        List<(string, string?)> seen = [];

        while (true)
        {
            var got = await probe();

            if (!RetryCodes.Contains(got.Item1))
            {
                seen.Add(got);

                if (seen.Count >= Streak && seen.TakeLast(Streak).Distinct().Count() == 1)
                {
                    return got;
                }
            }

            if (FidelityTime.Monotonic() >= end)
            {
                throw Fail($"no stable outcome within {WaitS}s; reads {Py.Repr(seen.TakeLast(8).ToList())}");
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(2));
        }
    }

    /// <summary>
    /// Wait until both policies of a version are in effect for the role's session. The sentinel read this
    /// version denies is refused and the other one served, several times.
    /// </summary>
    private static async Task AwaitVersion(FidelityContext ctx, AmazonSQSClient sqs, AmazonS3Client s3, string url, string bucket, int flip, string label)
    {
        Func<Task>[] reads =
        [
            () => sqs.ListQueueTagsAsync(new ListQueueTagsRequest { QueueUrl = url }),
            () => sqs.ListDeadLetterSourceQueuesAsync(new ListDeadLetterSourceQueuesRequest { QueueUrl = url }),
        ];
        var end = Deadline(ctx, WaitS);
        var streak = 0;
        (string, string, string, string)? last = null;

        while (streak < Streak)
        {
            last = (
                (await Outcome(reads[flip])).Item1,
                (await Outcome(reads[1 - flip])).Item1,
                (await Read(s3, bucket, $"marker-{flip}")).Item1,
                (await Read(s3, bucket, $"marker-{1 - flip}")).Item1);
            streak = last == ("AccessDenied", "OK", "AccessDenied", "OK") ? streak + 1 : 0;

            if (streak >= Streak)
            {
                return;
            }

            if (FidelityTime.Monotonic() >= end)
            {
                throw Fail($"policy version {Py.Repr(label)} not in effect within {WaitS}s; last {Py.Repr(last)}");
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(2));
        }
    }

    private static async Task MakeBucket(FidelityContext ctx, AmazonS3Client s3, string name)
    {
        var spec = new PutBucketRequest { BucketName = name };

        if (ctx.Region != "us-east-1")
        {
            spec.BucketRegionName = ctx.Region;
        }

        await Paced(() => s3.PutBucketAsync(spec));

        async Task EmptyAndDelete()
        {
            await foreach (var page in s3.Paginators.ListObjectsV2(new ListObjectsV2Request { BucketName = name }).Responses)
            {
                foreach (var obj in (page.S3Objects ?? []))
                {
                    await Paced(() => s3.DeleteObjectAsync(new DeleteObjectRequest { BucketName = name, Key = obj.Key }));
                }
            }

            await Paced(() => s3.DeleteBucketAsync(new DeleteBucketRequest { BucketName = name }));
        }

        ctx.OnCleanup(Teardown(EmptyAndDelete, "NoSuchBucket"));
        await Paced(() => s3.PutBucketTaggingAsync(new PutBucketTaggingRequest
        {
            BucketName = name,
            TagSet = [new S3Tag { Key = "sim2real", Value = Check }],
        }));
    }

    private static async Task<(string, string)> MakeRole(FidelityContext ctx, AmazonIdentityManagementServiceClient iam, string account, JsonNode? policy)
    {
        var name = FidelityContext.UniqueName("sim2real-behav-notprincipal-role-");
        JsonNode? trust = new JsonObject
        {
            ["Version"] = "2012-10-17",
            ["Statement"] = new JsonArray(new JsonObject
            {
                ["Effect"] = "Allow",
                ["Principal"] = new JsonObject { ["AWS"] = $"arn:aws:iam::{account}:root" },
                ["Action"] = "sts:AssumeRole",
            }),
        };
        string arn = (await Paced(() => iam.CreateRoleAsync(new CreateRoleRequest
        {
            RoleName = name,
            AssumeRolePolicyDocument = Dumps(trust),
            Tags = [new IamTag { Key = "sim2real", Value = Check }],
        }))).Role.Arn;
        ctx.OnCleanup(Teardown(() => Paced(() => iam.DeleteRoleAsync(new DeleteRoleRequest { RoleName = name })), "NoSuchEntity"));
        await Paced(() => iam.PutRolePolicyAsync(new PutRolePolicyRequest { RoleName = name, PolicyName = "allow", PolicyDocument = Dumps(policy) }));
        ctx.OnCleanup(Teardown(
            () => Paced(() => iam.DeleteRolePolicyAsync(new DeleteRolePolicyRequest { RoleName = name, PolicyName = "allow" })),
            "NoSuchEntity"));
        return (name, arn);
    }

    /// <summary>
    /// An IAM user with `policy` and one access key: (ARN, creds) once STS accepts the key.
    /// </summary>
    private static async Task<(string, AWSCredentials)> MakeUser(FidelityContext ctx, AmazonIdentityManagementServiceClient iam, JsonNode? policy)
    {
        var name = FidelityContext.UniqueName("sim2real-behav-notprincipal-user-");
        string arn = (await Paced(() => iam.CreateUserAsync(new CreateUserRequest
        {
            UserName = name,
            Tags = [new IamTag { Key = "sim2real", Value = Check }],
        }))).User.Arn;
        ctx.OnCleanup(Teardown(() => Paced(() => iam.DeleteUserAsync(new DeleteUserRequest { UserName = name })), "NoSuchEntity"));
        await Paced(() => iam.PutUserPolicyAsync(new PutUserPolicyRequest { UserName = name, PolicyName = "allow", PolicyDocument = Dumps(policy) }));
        ctx.OnCleanup(Teardown(
            () => Paced(() => iam.DeleteUserPolicyAsync(new DeleteUserPolicyRequest { UserName = name, PolicyName = "allow" })),
            "NoSuchEntity"));
        AccessKey key = (await Paced(() => iam.CreateAccessKeyAsync(new CreateAccessKeyRequest { UserName = name }))).AccessKey;
        var keyId = key.AccessKeyId;
        ctx.OnCleanup(Teardown(
            () => Paced(() => iam.DeleteAccessKeyAsync(new DeleteAccessKeyRequest { UserName = name, AccessKeyId = keyId })),
            "NoSuchEntity"));
        var creds = new BasicAWSCredentials(keyId, key.SecretAccessKey);
        var sts = ctx.StsClient(credentials: creds);
        await Await(
            ctx,
            async () => await Outcome(() => sts.GetCallerIdentityAsync(new GetCallerIdentityRequest())) == ("OK", null),
            "the user's new key accepted");
        return (arn, creds);
    }

    /// <summary>
    /// Session credentials for `role_arn`; a new role is retried until STS accepts it.
    /// </summary>
    private static async Task<AWSCredentials> Assume(FidelityContext ctx, string roleArn)
    {
        var sts = ctx.Sts;
        var end = Deadline(ctx, 90.0);

        Credentials got = default!;
        while (true)
        {
            try
            {
                got = (await sts.AssumeRoleAsync(new AssumeRoleRequest { RoleArn = roleArn, RoleSessionName = Session })).Credentials;
                break;
            }
            catch (AmazonServiceException exc)
            {
                if (exc.ErrorCode != "AccessDenied" || FidelityTime.Monotonic() >= end)
                {
                    throw;
                }

                await FidelityTime.Delay(TimeSpan.FromSeconds(2));
            }
        }

        return got;
    }
}
