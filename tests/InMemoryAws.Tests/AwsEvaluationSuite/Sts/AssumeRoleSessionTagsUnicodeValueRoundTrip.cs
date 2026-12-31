// Translated from behavioral/sts/check_assume_role_session_tags_unicode_value_round_trip.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Text.Json.Nodes;
using Amazon.IdentityManagement;
using Amazon.IdentityManagement.Model;
using Amazon.Runtime;
using Amazon.SecurityToken;
using Amazon.SecurityToken.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.IamFidelity;
using StsTag = Amazon.SecurityToken.Model.Tag;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Sts;

/// <summary>sts.assume-role-session-tags-unicode-value-round-trip</summary>
[Category("AwsEvaluationSuite")]
public sealed class AssumeRoleSessionTagsUnicodeValueRoundTrip
{
    /// <summary>
    /// A unicode session tag value is preserved exactly in aws:PrincipalTag: an exact-match role condition
    /// denies the session with no tag or a diacritics-stripped value, and allows the exact unicode value.
    /// </summary>
    [Test]
    [DisplayName("sts.assume-role-session-tags-unicode-value-round-trip")]
    [KnownFidelityGap(FidelityGap.Other, "the check expects the denial without the pointer to its authorization details, which the suite's other IAM checks expect and the cloud sends")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var iam = ctx.Iam;
        var sts = ctx.Sts;
        var accountId = (await sts.GetCallerIdentityAsync(new GetCallerIdentityRequest())).Account;

        var userName = FidelityContext.UniqueName("sim2real-behav-tagrt-");
        await iam.CreateUserAsync(new CreateUserRequest { UserName = userName });
        ctx.OnCleanup(() => iam.DeleteUserAsync(new DeleteUserRequest { UserName = userName }));
        var userArn = $"arn:aws:iam::{accountId}:user/{userName}";

        var roleName = FidelityContext.UniqueName("sim2real-behav-tagrt-role-");
        var tagValue = "Caf\u00e9-Z\u00fcrich-\u5317\u4eac";
        JsonNode? roleTrust = new JsonObject
        {
            ["Version"] = "2012-10-17",
            ["Statement"] = new JsonArray(
                new JsonObject
                {
                    ["Sid"] = "AllowAssume",
                    ["Effect"] = "Allow",
                    ["Principal"] = new JsonObject { ["AWS"] = userArn },
                    ["Action"] = "sts:AssumeRole",
                },
                new JsonObject
                {
                    ["Sid"] = "AllowTagSession",
                    ["Effect"] = "Allow",
                    ["Principal"] = new JsonObject { ["AWS"] = userArn },
                    ["Action"] = "sts:TagSession",
                }),
        };
        var roleArn = await CreateRoleWithNewPrincipal(iam, roleName, Dumps(roleTrust));
        ctx.OnCleanup(() => iam.DeleteRoleAsync(new DeleteRoleRequest { RoleName = roleName }));

        var rolePolicyName = "sim2real-behav-tagrt-policy";
        JsonNode? rolePolicy = new JsonObject
        {
            ["Version"] = "2012-10-17",
            ["Statement"] = new JsonArray(new JsonObject
            {
                ["Effect"] = "Allow",
                ["Action"] = "iam:ListRoles",
                ["Resource"] = "*",
                ["Condition"] = new JsonObject { ["StringEquals"] = new JsonObject { ["aws:PrincipalTag/Team"] = tagValue } },
            }),
        };
        await iam.PutRolePolicyAsync(new PutRolePolicyRequest
        {
            RoleName = roleName,
            PolicyName = rolePolicyName,
            PolicyDocument = Dumps(rolePolicy),
        });
        ctx.OnCleanup(() => iam.DeleteRolePolicyAsync(new DeleteRolePolicyRequest { RoleName = roleName, PolicyName = rolePolicyName }));

        var userPolicyName = "sim2real-behav-tagrt-user-policy";
        JsonNode? userPolicy = new JsonObject
        {
            ["Version"] = "2012-10-17",
            ["Statement"] = new JsonArray(new JsonObject { ["Effect"] = "Allow", ["Action"] = "sts:AssumeRole", ["Resource"] = "*" }),
        };
        await iam.PutUserPolicyAsync(new PutUserPolicyRequest
        {
            UserName = userName,
            PolicyName = userPolicyName,
            PolicyDocument = Dumps(userPolicy),
        });
        ctx.OnCleanup(() => iam.DeleteUserPolicyAsync(new DeleteUserPolicyRequest { UserName = userName, PolicyName = userPolicyName }));

        var accessKey = (await iam.CreateAccessKeyAsync(new CreateAccessKeyRequest { UserName = userName })).AccessKey;
        ctx.OnCleanup(() => iam.DeleteAccessKeyAsync(new DeleteAccessKeyRequest { UserName = userName, AccessKeyId = accessKey.AccessKeyId }));
        JsonNode? userCreds = new JsonObject { ["AccessKeyId"] = accessKey.AccessKeyId, ["SecretAccessKey"] = accessKey.SecretAccessKey };
        var baseClient = ctx.StsClient(credentials: SigningCredentials(userCreds!));
        await WaitForNewCredentials(baseClient);

        // Without the matching principal tag, the condition never holds -> implicit deny.
        var noTagCreds = await WaitForAssumeRole(baseClient, new AssumeRoleRequest { RoleArn = roleArn, RoleSessionName = "no-tag-session" });
        var noTagIam = ctx.IamClient(credentials: noTagCreds);
        var (code, message) = await Error(() => noTagIam.ListRolesAsync(new ListRolesRequest()));
        Ensure(code == "AccessDenied", code);
        Ensure(message == ListRolesDeniedMessage(accountId, roleName, "no-tag-session"), message);

        // A value differing only by stripped diacritics must fail: this separates value fidelity
        // from mere key presence.
        var wrongTagValue = "Cafe-Zurich-\u5317\u4eac";
        Ensure(wrongTagValue != tagValue, Py.Repr((wrongTagValue, tagValue)));
        var mismatchedCreds = await WaitForAssumeRole(
            baseClient,
            new AssumeRoleRequest
            {
                RoleArn = roleArn,
                RoleSessionName = "mismatched-tag-session",
                Tags = [new StsTag { Key = "Team", Value = wrongTagValue }],
            });
        var mismatchedIam = ctx.IamClient(credentials: mismatchedCreds);
        (code, message) = await Error(() => mismatchedIam.ListRolesAsync(new ListRolesRequest()));
        Ensure(code == "AccessDenied", code);
        Ensure(message == ListRolesDeniedMessage(accountId, roleName, "mismatched-tag-session"), message);

        // With the exact unicode tag value, the condition holds -> allowed.
        var taggedCreds = await WaitForAssumeRole(
            baseClient,
            new AssumeRoleRequest { RoleArn = roleArn, RoleSessionName = "tagged-session", Tags = [new StsTag { Key = "Team", Value = tagValue }] });
        var taggedIam = ctx.IamClient(credentials: taggedCreds);
        var result = await taggedIam.ListRolesAsync(new ListRolesRequest());
        List<string> roleNames = (result.Roles ?? []).Select(r => r.RoleName).ToList();
        Ensure(roleNames.Contains(roleName), Py.Repr((roleName, roleNames)));
    }

    /// <summary>
    /// CreateRole retried through MalformedPolicyDocument ("Invalid principal in policy"), which IAM
    /// returns while a just-created principal propagates.
    /// </summary>
    private static async Task<string> CreateRoleWithNewPrincipal(AmazonIdentityManagementServiceClient iamClient, string roleName, string trustPolicyJson, double timeoutS = 20.0, double intervalS = 2.0)
    {
        var deadline = FidelityTime.Monotonic() + timeoutS;
        AmazonServiceException? lastErr = null;

        while (FidelityTime.Monotonic() < deadline)
        {
            try
            {
                return (await iamClient.CreateRoleAsync(new CreateRoleRequest { RoleName = roleName, AssumeRolePolicyDocument = trustPolicyJson })).Role.Arn;
            }
            catch (AmazonServiceException err)
            {
                if (err.ErrorCode != "MalformedPolicyDocument")
                {
                    throw;
                }

                lastErr = err;
                await FidelityTime.Delay(TimeSpan.FromSeconds(intervalS));
            }
        }

        throw Fail($"create_role never accepted the new principal within {timeoutS}s: {lastErr?.Message}");
    }

    private static async Task WaitForNewCredentials(AmazonSecurityTokenServiceClient stsClient, double timeoutS = 30.0, double intervalS = 2.0)
    {
        var deadline = FidelityTime.Monotonic() + timeoutS;
        AmazonServiceException? lastErr = null;

        while (FidelityTime.Monotonic() < deadline)
        {
            try
            {
                await stsClient.GetCallerIdentityAsync(new GetCallerIdentityRequest());
                return;
            }
            catch (AmazonServiceException err)
            {
                var code = err.ErrorCode;

                if (code is not ("InvalidClientTokenId" or "AccessDenied"))
                {
                    throw;
                }

                lastErr = err;
                await FidelityTime.Delay(TimeSpan.FromSeconds(intervalS));
            }
        }

        throw Fail($"new access key never became active within {timeoutS}s: {lastErr?.Message}");
    }

    private static async Task<Credentials> WaitForAssumeRole(AmazonSecurityTokenServiceClient stsClient, AssumeRoleRequest kwargs, double timeoutS = 30.0, double intervalS = 2.0)
    {
        var deadline = FidelityTime.Monotonic() + timeoutS;
        AmazonServiceException? lastErr = null;

        while (FidelityTime.Monotonic() < deadline)
        {
            try
            {
                return (await stsClient.AssumeRoleAsync(kwargs)).Credentials;
            }
            catch (AmazonServiceException err)
            {
                if (err.ErrorCode != "AccessDenied")
                {
                    throw;
                }

                lastErr = err;
                await FidelityTime.Delay(TimeSpan.FromSeconds(intervalS));
            }
        }

        throw Fail($"assume_role never became permitted within {timeoutS}s: {lastErr?.Message}");
    }

    /// <summary>
    /// `(code, message)` of the refusal `fn()` raises; raises if the call succeeds.
    /// </summary>
    private static Task<(string Code, string Message)> Error(Func<Task> fn) =>
        IamFidelity.Error(fn, "expected the call to be refused, but it succeeded");

    private static string ListRolesDeniedMessage(string accountId, string roleName, string sessionName)
    {
        return $"User: arn:aws:sts::{accountId}:assumed-role/{roleName}/{sessionName} is not authorized to perform: iam:ListRoles on resource: arn:aws:iam::{accountId}:role/ because no identity-based policy allows the iam:ListRoles action";
    }
}
