// Translated from behavioral/iam/check_bucket_policy_grant_to_role_session_or_account_under_a_boundary_or_session_policy.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Amazon.IdentityManagement;
using Amazon.IdentityManagement.Model;
using Amazon.Runtime;
using Amazon.S3;
using Amazon.S3.Model;
using Amazon.SecurityToken.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.IamFidelity;
using IamTag = Amazon.IdentityManagement.Model.Tag;
using S3Tag = Amazon.S3.Model.Tag;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Iam;

/// <summary>iam.bucket-policy-grant-to-role-session-or-account-under-a-boundary-or-session-policy</summary>
[Category("AwsEvaluationSuite")]
public sealed class BucketPolicyGrantToRoleSessionOrAccountUnderABoundaryOrSessionPolicy
{
    private const string Check = "bucket-policy-grant-to-role-session-or-account-under-a-boundary-or-session-policy";

    private const int PaceS = 2;
    private const int Streak = 3;
    private const double SettleS = 150.0;
    private static readonly HashSet<string> RetryCodes = new()
    {
        "InvalidClientTokenId",
        "InvalidAccessKeyId",
        "ExpiredToken",
    };
    private const string Key = "data.txt";
    private static readonly byte[] Body = "bucket-policy-grant-payload"u8.ToArray();
    private const string Session = "sim2real-behav-grantlimit";

    // What GetObject answers for each (limit on the caller, principal form the bucket policy grants).
    // "allowed" or the policy type S3 names as withholding the action.
    private static readonly Dictionary<(string, string), string> Expected = new Dictionary<(string, string), string>
    {
        [("boundary", "role")] = "permissions boundary",
        [("boundary", "session")] = "allowed",
        [("boundary", "account")] = "identity-based policy",
        [("session-policy", "role")] = "session policy",
        [("session-policy", "session")] = "allowed",
        [("session-policy", "account")] = "identity-based policy",
    };
    private static readonly string[] Forms = ["role", "session", "account"];
    private static readonly string[] Limits = ["boundary", "session-policy"];
    private static readonly JsonNode? SqsOnly = new JsonObject
    {
        ["Version"] = "2012-10-17",
        ["Statement"] = new JsonArray(new JsonObject { ["Effect"] = "Allow", ["Action"] = "sqs:*", ["Resource"] = "*" }),
    };

    // AWS may append where to read a denial's full authorization details; the decision's own wording
    // ends before that suffix, which carries a per-request id.
    private static readonly Regex Details = new Regex(@"\. Go to https://\S+ for complete details, or call the GetRequestAuthorizationDetails API with the following authorization id: \S+$", RegexOptions.CultureInvariant);

    /// <summary>
    /// A same-account bucket grant to a session's own ARN admits it although its boundary or session policy
    /// allows nothing on S3; a grant to its role is refused naming that limit, and one to the account is
    /// refused naming the identity-based policy, as an account grant delegates to IAM. Reference:
    /// https://docs.aws.amazon.com/IAM/latest/UserGuide/reference_policies_evaluation-logic_policy-eval-denyallow.html
    /// </summary>
    [Test]
    [DisplayName("iam.bucket-policy-grant-to-role-session-or-account-under-a-boundary-or-session-policy")]
    [KnownFidelityGap(FidelityGap.IamEnforcement, "S3 does not apply the caller's IAM policies: nor does a bucket policy see the role or session calling")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var account = ctx.Account;
        var iam = ctx.Iam;
        var s3 = ctx.S3;

        var bucket = FidelityContext.UniqueName("sim2real-behav-grantlimit-");
        await MakeBucket(ctx, s3, bucket);
        await Paced(() => s3.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = Key, InputStream = new MemoryStream(Body) }));

        foreach (var flip in new[] { 0, 1 })
        {
            await Paced(() => s3.PutObjectAsync(new PutObjectRequest
            {
                BucketName = bucket,
                Key = $"marker-{flip}",
                InputStream = new MemoryStream("marker"u8.ToArray()),
            }));
        }

        var boundaryArn = await MakePolicy(ctx, iam, FidelityContext.UniqueName("sim2real-behav-grantlimit-bnd-"));
        var roles = new Dictionary<string, string>
        {
            ["boundary"] = await MakeRole(ctx, iam, account, "bnd", boundaryArn),
            ["session-policy"] = await MakeRole(ctx, iam, account, "sp", null),
            ["observer"] = await MakeRole(ctx, iam, account, "obs", null),
        };
        var observerName = roles["observer"].Split("/").ToList()[^1];
        JsonNode? markerRead = new JsonObject
        {
            ["Version"] = "2012-10-17",
            ["Statement"] = new JsonArray(new JsonObject
            {
                ["Effect"] = "Allow",
                ["Action"] = "s3:GetObject",
                ["Resource"] = $"arn:aws:s3:::{bucket}/marker-*",
            }),
        };
        await Paced(() => iam.PutRolePolicyAsync(new PutRolePolicyRequest
        {
            RoleName = observerName,
            PolicyName = "markers",
            PolicyDocument = Dumps(markerRead),
        }));
        ctx.OnCleanup(Teardown(
            () => Paced(() => iam.DeleteRolePolicyAsync(new DeleteRolePolicyRequest { RoleName = observerName, PolicyName = "markers" })),
            "NoSuchEntity"));
        var clients = new Dictionary<string, AmazonS3Client>
        {
            ["boundary"] = ctx.S3Client(credentials: await Assume(ctx, roles["boundary"], null)),
            ["session-policy"] = ctx.S3Client(credentials: await Assume(ctx, roles["session-policy"], SqsOnly?.DeepClone())),
            ["observer"] = ctx.S3Client(credentials: await Assume(ctx, roles["observer"], null)),
        };
        var sessionArn = Limits.ToDictionary(limit => limit, limit => $"arn:aws:sts::{account}:assumed-role/{roles[limit].Split("/").ToList()[^1]}/{Session}");

        var observer = clients["observer"];
        await Await(ctx, async () => await Read(observer, bucket, "marker-0") == ("OK", null), "observer reads");
        var observed = new Dictionary<(string Limit, string Form), (string, string?)>();

        foreach (var (n, form) in Forms.Select((x, i) => (i, x)))
        {
            var flip = n % 2;

            JsonNode? grantee = null;
            if (form == "role")
            {
                grantee = new JsonObject { ["AWS"] = ToJson(Limits.Select(limit => roles[limit]).ToList()) };
            }
            else if (form == "session")
            {
                grantee = new JsonObject { ["AWS"] = ToJson(Limits.Select(limit => sessionArn[limit]).ToList()) };
            }
            else
            {
                grantee = new JsonObject { ["AWS"] = $"arn:aws:iam::{account}:root" };
            }

            JsonNode? doc = new JsonObject
            {
                ["Version"] = "2012-10-17",
                ["Statement"] = new JsonArray(
                    new JsonObject
                    {
                        ["Sid"] = "Subject",
                        ["Effect"] = "Allow",
                        ["Principal"] = grantee?.DeepClone(),
                        ["Action"] = "s3:GetObject",
                        ["Resource"] = $"arn:aws:s3:::{bucket}/{Key}",
                    },
                    new JsonObject
                    {
                        ["Sid"] = "Marker",
                        ["Effect"] = "Deny",
                        ["Principal"] = new JsonObject { ["AWS"] = roles["observer"] },
                        ["Action"] = "s3:GetObject",
                        ["Resource"] = $"arn:aws:s3:::{bucket}/marker-{flip}",
                    }),
            };
            await Paced(() => s3.PutBucketPolicyAsync(new PutBucketPolicyRequest { BucketName = bucket, Policy = Dumps(doc) }));
            await AwaitMarker(ctx, observer, bucket, form, flip);

            foreach (var limit in Limits)
            {
                observed[(limit, form)] = await Settled(ctx, () => Read(clients[limit], bucket));
            }
        }

        var want = new Dictionary<(string Limit, string Form), (string, string?)>();

        foreach (var ((limit, form), verdict) in Expected)
        {
            if (verdict == "allowed")
            {
                want[(limit, form)] = ("OK", null);
            }
            else
            {
                want[(limit, form)] = ("AccessDenied", Denied(sessionArn[limit], bucket, verdict));
            }
        }

        var mismatched = want.Keys.Where(k => observed[k] != want[k]).Order().ToDictionary(k => k, k => observed[k]);
        Ensure(
            mismatched.Count == 0,
            $"GetObject outcomes differ from the expected ones for {Py.Repr(mismatched.Keys.ToList())}; every observation: {Py.Repr(observed)}");
    }

    /// <summary>
    /// A denial message without the per-request authorization-details suffix.
    /// </summary>
    private static string? Plain(string? message)
    {
        return !string.IsNullOrEmpty(message) ? Details.Replace(message, "") : message;
    }

    /// <summary>
    /// S3's AccessDenied message when no policy of `policy_type` allows the read.
    /// </summary>
    private static string Denied(string callerArn, string bucket, string policyType)
    {
        return $"User: {callerArn} is not authorized to perform: s3:GetObject on resource: \"arn:aws:s3:::{bucket}/{Key}\" because no {policyType} allows the s3:GetObject action";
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

    /// <summary>
    /// ("OK", None) when the object's bytes come back, else (error code, message).
    /// </summary>
    private static async Task<(string, string?)> Read(AmazonS3Client client, string bucket, string key = Key)
    {
        byte[] body;
        try
        {
            body = await S3Fidelity.GetBytes(client, bucket, key);
        }
        catch (AmazonServiceException exc)
        {
            var err = exc;
            return (err.ErrorCode, Plain(err.Message));
        }

        return key != Key || body.SequenceEqual(Body) ? ("OK", null) : ("OK-wrong-body", Py.Repr(body.Take(64).ToArray()));
    }

    /// <summary>
    /// The outcome `probe` gives on several consecutive reads; fresh-credential codes repeat.
    /// </summary>
    private static async Task<(string, string?)> Settled(FidelityContext ctx, Func<Task<(string, string?)>> probe)
    {
        var end = Deadline(ctx, SettleS);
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
                throw Fail($"no stable outcome within {SettleS}s; reads {Py.Repr(seen.TakeLast(8).ToList())}");
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(2));
        }
    }

    private static async Task Await(FidelityContext ctx, Func<Task<bool>> ready, string what)
    {
        var end = Deadline(ctx, SettleS);

        while (!(await ready()))
        {
            if (FidelityTime.Monotonic() >= end)
            {
                throw Fail($"{what}: not reached within {SettleS}s");
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(2));
        }
    }

    /// <summary>
    /// Wait until the bucket policy for `form` is in effect, as the observer's markers show. The marker
    /// this version denies is refused and the other one served, several times in a row.
    /// </summary>
    private static async Task AwaitMarker(FidelityContext ctx, AmazonS3Client observer, string bucket, string form, int flip)
    {
        var end = Deadline(ctx, SettleS);
        var streak = 0;
        (string, string)? last = null;

        while (streak < Streak)
        {
            last = ((await Read(observer, bucket, $"marker-{flip}")).Item1, (await Read(observer, bucket, $"marker-{1 - flip}")).Item1);
            streak = last == ("AccessDenied", "OK") ? streak + 1 : 0;

            if (streak >= Streak)
            {
                return;
            }

            if (FidelityTime.Monotonic() >= end)
            {
                throw Fail($"bucket policy for {Py.Repr(form)} not in effect within {SettleS}s; last {Py.Repr(last)}");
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

    private static async Task<string> MakePolicy(FidelityContext ctx, AmazonIdentityManagementServiceClient iam, string name)
    {
        string arn = (await Paced(() => iam.CreatePolicyAsync(new CreatePolicyRequest
        {
            PolicyName = name,
            PolicyDocument = Dumps(SqsOnly),
            Tags = [new IamTag { Key = "sim2real", Value = Check }],
        }))).Policy.Arn;
        ctx.OnCleanup(Teardown(() => Paced(() => iam.DeletePolicyAsync(new DeletePolicyRequest { PolicyArn = arn })), "NoSuchEntity"));
        return arn;
    }

    private static async Task<string> MakeRole(FidelityContext ctx, AmazonIdentityManagementServiceClient iam, string account, string label, string? boundary)
    {
        var name = FidelityContext.UniqueName($"sim2real-behav-grantlimit-{label}-");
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
        var spec = new CreateRoleRequest
        {
            RoleName = name,
            AssumeRolePolicyDocument = Dumps(trust),
            Tags = [new IamTag { Key = "sim2real", Value = Check }],
        };

        if (!string.IsNullOrEmpty(boundary))
        {
            spec.PermissionsBoundary = boundary;
        }

        string arn = (await Paced(() => iam.CreateRoleAsync(spec))).Role.Arn;
        ctx.OnCleanup(Teardown(() => Paced(() => iam.DeleteRoleAsync(new DeleteRoleRequest { RoleName = name })), "NoSuchEntity"));
        return arn;
    }

    /// <summary>
    /// Session credentials for `role_arn`; a new role is retried until STS accepts it.
    /// </summary>
    private static async Task<AWSCredentials> Assume(FidelityContext ctx, string roleArn, JsonNode? sessionPolicy)
    {
        var sts = ctx.Sts;
        var spec = new AssumeRoleRequest { RoleArn = roleArn, RoleSessionName = Session };

        if (sessionPolicy is not null)
        {
            spec.Policy = Dumps(sessionPolicy);
        }

        var end = Deadline(ctx, 90.0);

        Credentials got = default!;
        while (true)
        {
            try
            {
                got = (await sts.AssumeRoleAsync(spec)).Credentials;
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
