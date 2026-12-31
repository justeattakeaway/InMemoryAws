// Translated from behavioral/iam__s3__sts/check_role_session_get_object_denied_until_attached_policy_applies_and_again_after_detach.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Amazon.IdentityManagement.Model;
using Amazon.Runtime;
using Amazon.S3;
using Amazon.S3.Model;
using Amazon.SecurityToken;
using Amazon.SecurityToken.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.IamFidelity;
using IamTag = Amazon.IdentityManagement.Model.Tag;

namespace InMemoryAws.Tests.AwsEvaluationSuite.IamS3Sts;

/// <summary>iam__s3__sts.role-session-get-object-denied-until-attached-policy-applies-and-again-after-detach</summary>
[Category("AwsEvaluationSuite")]
public sealed class RoleSessionGetObjectDeniedUntilAttachedPolicyAppliesAndAgainAfterDetach
{
    private const string Check = "role-session-get-object-denied-until-attached-policy-applies-and-again-after-detach";

    private const string Key = "report.csv";
    private static readonly byte[] Body = "id,total\n1,42\n"u8.ToArray();
    private const string Session = "attach-probe";

    /// <summary>
    /// An existing role session is refused GetObject until a policy attached to its role applies, is then
    /// served the object, and is refused again once DetachRolePolicy takes effect. Reference:
    /// https://docs.aws.amazon.com/IAM/latest/APIReference/API_AttachRolePolicy.html
    /// </summary>
    [Test]
    [DisplayName("iam__s3__sts.role-session-get-object-denied-until-attached-policy-applies-and-again-after-detach")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var iam = ctx.Iam;
        var s3 = ctx.S3;
        var sts = ctx.Sts;

        var bucket = FidelityContext.UniqueName("sim2real-xsvc-");
        var create = new PutBucketRequest { BucketName = bucket };
        // S3 refuses a LocationConstraint naming us-east-1
        if (ctx.Region != "us-east-1")
        {
            create.BucketRegionName = ctx.Region;
        }

        await s3.PutBucketAsync(create);
        ctx.OnCleanup(Teardown(() => EmptyAndDeleteBucket(s3, bucket), "NoSuchBucket"));
        await s3.PutObjectAsync(new PutObjectRequest { BucketName = bucket, Key = Key, InputStream = new MemoryStream(Body) });

        var policyName = FidelityContext.UniqueName("sim2real-xsvc-");
        var policyArn = (await iam.CreatePolicyAsync(new CreatePolicyRequest
        {
            PolicyName = policyName,
            PolicyDocument = Dumps(new JsonObject
            {
                ["Version"] = "2012-10-17",
                ["Statement"] = new JsonArray(new JsonObject
                {
                    ["Effect"] = "Allow",
                    ["Action"] = "s3:GetObject",
                    ["Resource"] = $"arn:aws:s3:::{bucket}/{Key}",
                }),
            }),
            Tags = [new IamTag { Key = "sim2real", Value = Check }],
        })).Policy.Arn;
        ctx.OnCleanup(Teardown(() => iam.DeletePolicyAsync(new DeletePolicyRequest { PolicyArn = policyArn }), "NoSuchEntity"));
        Ensure(
            policyName.StartsWith("sim2real-xsvc-", StringComparison.Ordinal) && Py.FullMatch($@"arn:[^:]+:iam::{ctx.Account}:policy/{Regex.Escape(policyName)}", policyArn).Success,
            $"CreatePolicy returned ARN {Py.Repr(policyArn)} for policy {Py.Repr(policyName)}");

        var role = FidelityContext.UniqueName("sim2real-xsvc-");
        JsonNode? trust = new JsonObject
        {
            ["Version"] = "2012-10-17",
            ["Statement"] = new JsonArray(new JsonObject
            {
                ["Effect"] = "Allow",
                ["Principal"] = new JsonObject { ["AWS"] = $"arn:aws:iam::{ctx.Account}:root" },
                ["Action"] = "sts:AssumeRole",
            }),
        };
        var roleArn = (await iam.CreateRoleAsync(new CreateRoleRequest
        {
            RoleName = role,
            AssumeRolePolicyDocument = Dumps(trust),
            Tags = [new IamTag { Key = "sim2real", Value = Check }],
        })).Role.Arn;
        ctx.OnCleanup(Teardown(() => iam.DeleteRoleAsync(new DeleteRoleRequest { RoleName = role }), "NoSuchEntity"));
        Ensure(
            role.StartsWith("sim2real-xsvc-", StringComparison.Ordinal) && Py.FullMatch($@"arn:[^:]+:iam::{ctx.Account}:role/{Regex.Escape(role)}", roleArn).Success,
            $"CreateRole returned ARN {Py.Repr(roleArn)} for role {Py.Repr(role)}");

        var creds = await Assume(sts, roleArn);
        Ensure(Py.FullMatch(@"ASIA[A-Z0-9]{16}", creds.AccessKeyId).Success, $"AssumeRole returned access key id {Py.Repr(creds.AccessKeyId)}");
        Ensure(
            !string.IsNullOrEmpty(creds.SecretAccessKey) && !string.IsNullOrEmpty(creds.SessionToken),
            "AssumeRole returned an empty secret access key or session token");
        var session = ctx.S3Client(credentials: creds);
        var expected = ("AccessDenied", $"User: arn:aws:sts::{ctx.Account}:assumed-role/{role}/{Session} is not authorized to perform: s3:GetObject on resource: \"arn:aws:s3:::{bucket}/{Key}\" because no identity-based policy allows the s3:GetObject action");

        var (body, refused) = await Read(session, bucket);
        Ensure(
            body is null && refused == expected,
            $"a session of a role with no policy got body {Py.Repr(body)} / refusal {Py.Repr(refused)}, expected {Py.Repr(expected)}");

        await iam.AttachRolePolicyAsync(new AttachRolePolicyRequest { RoleName = role, PolicyArn = policyArn });
        ctx.OnCleanup(Teardown(
            () => iam.DetachRolePolicyAsync(new DetachRolePolicyRequest { RoleName = role, PolicyArn = policyArn }),
            "NoSuchEntity"));
        var attached = await Settled(
            async () => ((await iam.ListAttachedRolePoliciesAsync(new ListAttachedRolePoliciesRequest { RoleName = role })).AttachedPolicies ?? []).Select(p => p.PolicyArn).ToList(),
            arns => Py.Equal(arns, new List<string> { policyArn }));
        Ensure(Py.Equal(attached, new List<string> { policyArn }), $"ListAttachedRolePolicies reported {attached.Count} policies");

        (body, _) = await Until(session, bucket, served: true);
        Ensure(Py.Equal(body, Body), $"the same session read {Py.Repr(body)} once the policy applied, expected {Py.Repr(Body)}");

        await iam.DetachRolePolicyAsync(new DetachRolePolicyRequest { RoleName = role, PolicyArn = policyArn });
        attached = await Settled(
            async () => ((await iam.ListAttachedRolePoliciesAsync(new ListAttachedRolePoliciesRequest { RoleName = role })).AttachedPolicies ?? []).Select(p => p.PolicyArn).ToList(),
            ps => ps.Count == 0);
        Ensure(attached.Count == 0, $"ListAttachedRolePolicies still reported {attached.Count} policies");

        (_, refused) = await Until(session, bucket, served: false);
        Ensure(refused == expected, $"after DetachRolePolicy the session was refused with {Py.Repr(refused)}, expected {Py.Repr(expected)}");
    }

    private static async Task EmptyAndDeleteBucket(AmazonS3Client s3, string bucket)
    {
        await S3Fidelity.EmptyAndDelete(s3, bucket);
    }

    /// <summary>
    /// Exponential wait between the bounded attempts of a propagation poll.
    /// </summary>
    private static async Task Backoff(int attempt)
    {
        await FidelityTime.Delay(TimeSpan.FromSeconds(Math.Min(Math.Pow(2.0, attempt), 15.0)));
    }

    /// <summary>
    /// `read()` once `done(value)` holds; IAM reads converge after a write (at most 10 reads).
    /// </summary>
    private static async Task<T> Settled<T>(Func<Task<T>> read, Func<T, bool> done)
    {
        T value = default!;

        foreach (var attempt in Enumerable.Range(0, 10))
        {
            value = await read();

            if (done(value))
            {
                return value;
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(Math.Min(Math.Pow(2.0, attempt), 8.0)));
        }

        return value;
    }

    /// <summary>
    /// AssumeRole, retried while a new role's trust policy is not yet honoured (at most 10 tries).
    /// </summary>
    private static async Task<Credentials> Assume(AmazonSecurityTokenServiceClient sts, string roleArn)
    {
        foreach (var attempt in Enumerable.Range(0, 10))
        {
            try
            {
                return (await sts.AssumeRoleAsync(new AssumeRoleRequest { RoleArn = roleArn, RoleSessionName = Session })).Credentials;
            }
            catch (AmazonServiceException exc)
            {
                if (exc.ErrorCode != "AccessDenied" || attempt == 9)
                {
                    throw;
                }
            }

            await Backoff(attempt);
        }

        throw Fail("unreachable");
    }

    /// <summary>
    /// `(body, None)` when GetObject is served, `(None, (code, message))` when it is refused.
    /// </summary>
    private static async Task<(byte[]? Body, (string, string)? Refused)> Read(AmazonS3Client s3, string bucket)
    {
        try
        {
            return (await S3Fidelity.GetBytes(s3, bucket, Key), null);
        }
        catch (AmazonServiceException exc)
        {
            return (null, (exc.ErrorCode, exc.Message));
        }
    }

    /// <summary>
    /// Poll GetObject until it is served (or refused, when `served` is False); at most 10 reads.
    /// </summary>
    private static async Task<(byte[]? Body, (string, string)? Refused)> Until(AmazonS3Client s3, string bucket, bool served)
    {
        (byte[]? Body, (string, string)? Refused) outcome = default;

        foreach (var attempt in Enumerable.Range(0, 10))
        {
            outcome = await Read(s3, bucket);

            if ((outcome.Body is not null) == served)
            {
                return outcome;
            }

            await Backoff(attempt);
        }

        var want = served ? "served" : "refused";
        throw Fail($"GetObject was never {want} within 10 polls; last outcome {Py.Repr(outcome)}");
    }
}
