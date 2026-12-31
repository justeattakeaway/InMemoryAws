// Translated from behavioral/sts/check_assume_role_managed_policy_arns_exceeding_max_count_rejected.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
#pragma warning disable CS0618 // The check reads PackedPolicySize, which the SDK marks obsolete.
using System.Text.Json.Nodes;
using Amazon.IdentityManagement;
using Amazon.IdentityManagement.Model;
using Amazon.Runtime;
using Amazon.SecurityToken;
using Amazon.SecurityToken.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.IamFidelity;
using IamTag = Amazon.IdentityManagement.Model.Tag;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Sts;

/// <summary>sts.assume-role-managed-policy-arns-exceeding-max-count-rejected</summary>
[Category("AwsEvaluationSuite")]
public sealed class AssumeRoleManagedPolicyArnsExceedingMaxCountRejected
{
    private const string Check = "assume-role-managed-policy-arns-exceeding-max-count-rejected";

    // 11 distinct, always-present AWS managed policies (owned by the "aws" account,
    // so existence is never in question) -- one more than the documented "up to 10
    // managed policy ARNs" limit for AssumeRole's PolicyArns parameter.
    private static readonly List<string> ElevenAwsManagedPolicies = 
    [
        "arn:aws:iam::aws:policy/ReadOnlyAccess",
        "arn:aws:iam::aws:policy/PowerUserAccess",
        "arn:aws:iam::aws:policy/AdministratorAccess",
        "arn:aws:iam::aws:policy/AmazonS3ReadOnlyAccess",
        "arn:aws:iam::aws:policy/AmazonEC2ReadOnlyAccess",
        "arn:aws:iam::aws:policy/AmazonDynamoDBReadOnlyAccess",
        "arn:aws:iam::aws:policy/AmazonRDSReadOnlyAccess",
        "arn:aws:iam::aws:policy/AWSLambda_ReadOnlyAccess",
        "arn:aws:iam::aws:policy/CloudWatchReadOnlyAccess",
        "arn:aws:iam::aws:policy/AmazonSNSReadOnlyAccess",
        "arn:aws:iam::aws:policy/AmazonSQSReadOnlyAccess",
    ];

    private const string OverLimitMessage = "The limit of ARNs for the PolicyArns parameter was exceeded. 10 ARNs can be requested at most in an API request.";

    /// <summary>
    /// Supplying more than 10 PolicyArns on AssumeRole is rejected as an out-of-range input error, while
    /// the identical call with 2 managed policy ARNs on the same role succeeds.
    /// </summary>
    [Test]
    [DisplayName("sts.assume-role-managed-policy-arns-exceeding-max-count-rejected")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var iam = ctx.Iam;
        var sts = ctx.Sts;
        var accountId = (await sts.GetCallerIdentityAsync(new GetCallerIdentityRequest())).Account;

        var roleName = FidelityContext.UniqueName("sim2real-polycount-role-");
        JsonNode? trustPolicy = new JsonObject
        {
            ["Version"] = "2012-10-17",
            ["Statement"] = new JsonArray(new JsonObject
            {
                ["Effect"] = "Allow",
                ["Principal"] = new JsonObject { ["AWS"] = $"arn:aws:iam::{accountId}:root" },
                ["Action"] = "sts:AssumeRole",
            }),
        };
        var roleArn = (await iam.CreateRoleAsync(new CreateRoleRequest
        {
            RoleName = roleName,
            AssumeRolePolicyDocument = Dumps(trustPolicy),
            Tags = [new IamTag { Key = "sim2real:managed", Value = "true" }, new IamTag { Key = "sim2real:check", Value = Check }],
        })).Role.Arn;
        ctx.OnCleanup(() => DeleteRoleIfExists(iam, roleName));

        var twoPolicyArns = ElevenAwsManagedPolicies.Take(2).ToList().Select(a => new PolicyDescriptorType { Arn = a }).ToList();
        var elevenPolicyArns = ElevenAwsManagedPolicies.Select(a => new PolicyDescriptorType { Arn = a }).ToList();

        // Positive control first: 2 managed policy ARNs (well under the limit)
        // succeeds. IAM trust propagation can lag a few seconds after CreateRole,
        // so poll rather than trust the first attempt.
        var control = await PollUntil(
            () => TryAssume(sts, roleArn, "sim2real-polycount-ctrl", twoPolicyArns),
            r => r is not null,
            timeoutS: 30.0,
            intervalS: 2.0);
        Ensure(control!.Credentials is not null, $"control assume_role with 2 managed policy ARNs returned no Credentials: {Py.Repr(control)}");
        Ensure(
            control!.PackedPolicySize!.Value < 100,
            $"expected PackedPolicySize < 100 for a 2-ARN control call, got {Py.Repr(control!.PackedPolicySize)}");

        // Break exactly one thing: 11 managed policy ARNs, one over the documented
        // 10-ARN limit (the ARNs themselves are all real, always-present AWS
        // managed policies, so this cannot be confused with an "ARN doesn't exist"
        // failure).
        var (code, message) = await Refusal(() => sts.AssumeRoleAsync(new AssumeRoleRequest
        {
            RoleArn = roleArn,
            RoleSessionName = "sim2real-polycount-over",
            PolicyArns = elevenPolicyArns,
        }));
        Ensure(code == "ValidationError", $"expected ValidationError, got {Py.Repr(code)}");
        Ensure(message == OverLimitMessage, message);

        // Effect absent: retrying the identical over-count request still fails the
        // same way -- STS is stateless, so no session was ever created for it.
        var (codeAgain, messageAgain) = await Refusal(() => sts.AssumeRoleAsync(new AssumeRoleRequest
        {
            RoleArn = roleArn,
            RoleSessionName = "sim2real-polycount-over2",
            PolicyArns = elevenPolicyArns,
        }));
        Ensure(codeAgain == "ValidationError", $"expected ValidationError on retry of the same over-count call, got {Py.Repr(codeAgain)}");
        Ensure(messageAgain == OverLimitMessage, messageAgain);

        // Positive control, repeated: the exact same role/call with only 2 policy
        // ARNs still succeeds, proving the rejection above was specific to the
        // count, not a blanket failure of this role/session.
        var control2 = await sts.AssumeRoleAsync(new AssumeRoleRequest
        {
            RoleArn = roleArn,
            RoleSessionName = "sim2real-polycount-ctrl2",
            PolicyArns = twoPolicyArns,
        });
        Ensure(
            control2.Credentials is not null,
            $"post-rejection control assume_role with 2 managed policy ARNs returned no Credentials: {Py.Repr(control2)}");
    }

    private static async Task<AssumeRoleResponse?> TryAssume(AmazonSecurityTokenServiceClient stsClient, string roleArn, string sessionName, List<PolicyDescriptorType> policyArns)
    {
        try
        {
            return await stsClient.AssumeRoleAsync(new AssumeRoleRequest
            {
                RoleArn = roleArn,
                RoleSessionName = sessionName,
                PolicyArns = policyArns,
            });
        }
        catch (AmazonServiceException exc)
        {
            if (exc.ErrorCode == "AccessDenied")
            {
                return null;
            }

            throw;
        }
    }

    private static async Task<T> PollUntil<T>(Func<Task<T>> probe, Func<T, bool> predicate, double timeoutS = 30.0, double intervalS = 2.0)
    {
        var deadline = FidelityTime.Monotonic() + timeoutS;
        var result = await probe();

        while (!predicate(result) && FidelityTime.Monotonic() < deadline)
        {
            await FidelityTime.Delay(TimeSpan.FromSeconds(intervalS));
            result = await probe();
        }

        if (!predicate(result))
        {
            throw Fail("condition not met within timeout");
        }

        return result;
    }

    /// <summary>
    /// (code, message) of the error `fn` raises; AssertionError when it succeeds.
    /// </summary>
    private static Task<(string Code, string Message)> Refusal<T>(Func<Task<T>> fn) =>
        IamFidelity.Error(fn, result => $"expected a refusal, but the call SUCCEEDED: {Py.Repr(result)}");

    private static async Task DeleteRoleIfExists(AmazonIdentityManagementServiceClient iam, string roleName)
    {
        try
        {
            await iam.DeleteRoleAsync(new DeleteRoleRequest { RoleName = roleName });
        }
        catch (AmazonServiceException exc)
        {
            if (exc.ErrorCode != "NoSuchEntity")
            {
                throw;
            }
        }
    }
}
