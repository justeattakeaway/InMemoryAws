// Translated from behavioral/sts/check_assume_role_external_id_required_denied.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Text.Json.Nodes;
using Amazon.IdentityManagement;
using Amazon.IdentityManagement.Model;
using Amazon.Runtime;
using Amazon.SecurityToken.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.IamFidelity;
using IamTag = Amazon.IdentityManagement.Model.Tag;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Sts;

/// <summary>sts.assume-role-external-id-required-denied</summary>
[Category("AwsEvaluationSuite")]
public sealed class AssumeRoleExternalIdRequiredDenied
{
    private const string Succeeded = "<call succeeded>";

    /// <summary>
    /// A role trust policy requiring sts:ExternalId denies AssumeRole calls that omit or mismatch it.
    /// </summary>
    [Test]
    [DisplayName("sts.assume-role-external-id-required-denied")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);

        var sts = ctx.Sts;

        // (code, message) of the error `fn` raises; the code is `_SUCCEEDED`, equal to no AWS code, when it succeeds.
        async Task<(string Code, string? Message)> Error(Func<Task> fn)
        {
            try
            {
                await fn();
            }
            catch (Exception exc)
            {
                if (exc is AmazonServiceException error)
                {
                    return (error.ErrorCode, error.Message);
                }

                return (exc.GetType().Name, exc.Message);
            }

            return (Succeeded, null);
        }

        async Task<T> PollUntil<T>(Func<Task<T>> probe, Func<T, bool> predicate, int timeoutS = 60, double intervalS = 1.0, string description = "condition")
        {
            var deadline = FidelityTime.Monotonic() + timeoutS;
            T last = default!;

            while (FidelityTime.Monotonic() < deadline)
            {
                last = await probe();

                if (predicate(last))
                {
                    return last;
                }

                await FidelityTime.Delay(TimeSpan.FromSeconds(intervalS));
            }

            throw Fail($"{description} not met within {timeoutS}s. Last result: {Py.Repr(last)}");
        }

        async Task<string> AccountId()
        {
            return (await sts.GetCallerIdentityAsync(new GetCallerIdentityRequest())).Account;
        }

        List<IamTag> TagsKv()
        {
            return [new IamTag { Key = "sim2real:managed", Value = "true" }, new IamTag { Key = "sim2real:prefix", Value = "sim2real-behav" }];
        }

        async Task<JsonNode?> DefaultTrustPolicy()
        {
            // Trust the current account root for the three session actions we exercise.
            var accountId = await AccountId();
            return new JsonObject
            {
                ["Version"] = "2012-10-17",
                ["Statement"] = new JsonArray(new JsonObject
                {
                    ["Effect"] = "Allow",
                    ["Principal"] = new JsonObject { ["AWS"] = $"arn:aws:iam::{accountId}:root" },
                    ["Action"] = new JsonArray("sts:AssumeRole", "sts:TagSession", "sts:SetSourceIdentity"),
                }),
            };
        }

        async Task WaitRoleAssumable(string roleArn, AssumeRoleRequest? assumeKwargs = null, int timeoutS = 120, double intervalS = 3.0)
        {
            var kwargs = assumeKwargs ?? new AssumeRoleRequest();

            async Task<bool?> Probe()
            {
                try
                {
                    await sts.AssumeRoleAsync(
                        With(kwargs, r =>
                        {
                            r.RoleArn = roleArn;
                            r.RoleSessionName = FidelityContext.UniqueName("sim2real-behav-probe-");
                        }));
                    return true;
                }
                catch (Exception)
                {
                    return false;
                }
            }

            await PollUntil(Probe, v => v == true, timeoutS, intervalS, $"role {roleArn} became assumable");
        }

        AmazonIdentityManagementServiceClient iam = default!;
        async Task<(string, string)> CreateAssumableRole(JsonNode? trustPolicy = null, int maxSessionDuration = 3600, JsonNode? inlinePolicy = null, AssumeRoleRequest? assumeKwargs = null, bool expectAssumable = true)
        {
            var roleName = FidelityContext.UniqueName("sim2real-behav-sts-role-");
            JsonNode? policy = trustPolicy ?? await DefaultTrustPolicy();
            var resp = await iam.CreateRoleAsync(new CreateRoleRequest
            {
                RoleName = roleName,
                AssumeRolePolicyDocument = Dumps(policy),
                MaxSessionDuration = maxSessionDuration,
                Tags = TagsKv(),
            });

            async Task DropRole()
            {
                try
                {
                    foreach (var pname in ((await iam.ListRolePoliciesAsync(new ListRolePoliciesRequest { RoleName = roleName })).PolicyNames ?? []))
                    {
                        try
                        {
                            await iam.DeleteRolePolicyAsync(new DeleteRolePolicyRequest { RoleName = roleName, PolicyName = pname });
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
                catch (AmazonServiceException exc)
                {
                    if (exc.ErrorCode != "NoSuchEntity")
                    {
                        throw;
                    }
                }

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

            ctx.OnCleanup(DropRole);
            var roleArn = resp.Role.Arn;

            if (inlinePolicy is not null)
            {
                await iam.PutRolePolicyAsync(new PutRolePolicyRequest
                {
                    RoleName = roleName,
                    PolicyName = "inline",
                    PolicyDocument = Dumps(inlinePolicy),
                });
            }

            if (expectAssumable)
            {
                await WaitRoleAssumable(roleArn, assumeKwargs);
            }

            return (roleName, roleArn);
        }

        async Task<JsonNode?> TrustPolicyForAccount(string? actions = null, JsonNode? extraCondition = null)
        {
            var accountId = await AccountId();
            JsonNode? stmt = new JsonObject
            {
                ["Effect"] = "Allow",
                ["Principal"] = new JsonObject { ["AWS"] = $"arn:aws:iam::{accountId}:root" },
                ["Action"] = actions is not null ? actions : "sts:AssumeRole",
            };

            if (extraCondition is not null)
            {
                stmt!["Condition"] = extraCondition?.DeepClone();
            }

            return new JsonObject { ["Version"] = "2012-10-17", ["Statement"] = new JsonArray((JsonNode?)stmt?.DeepClone()) };
        }

        iam = ctx.Iam;

        var expectedExternalId = FidelityContext.UniqueName("sim2real-behav-extid-");
        var trust = await TrustPolicyForAccount(extraCondition: new JsonObject
        {
            ["StringEquals"] = new JsonObject { ["sts:ExternalId"] = expectedExternalId },
        });
        var (roleName, roleArn) = await CreateAssumableRole(trust?.DeepClone(), expectAssumable: false);

        // expect_assumable=False means the role got no settle wait at all: IAM trust-policy propagation
        // is bounded instead by the poll below, since a fixed sleep cannot reliably outlast it. While it
        // settles AssumeRole may transiently succeed or report a different code -- so poll until the
        // denial STABILIZES instead of asserting single-shot (which flakes). Transient conditions must
        // NOT be latched as the terminal denial: _error falls back to type(exc).__name__ for anything
        // without a botocore response, so a throttle or network blip would satisfy `e[0] != _SUCCEEDED`,
        // end the poll immediately, and fail the AccessDenied assertion as a false negative. Keep
        // polling through these. A divergent *denial* code is deliberately still terminal, so the
        // assertion reports what the target actually said rather than a generic timeout.
        var transient = new HashSet<string>
        {
            "Throttling",
            "ThrottlingException",
            "RequestLimitExceeded",
            "TooManyRequestsException",
            "EndpointConnectionError",
            "ConnectionError",
            "ConnectTimeoutError",
            "ReadTimeoutError",
        };

        async Task<(string Code, string? Message)> PollUntilDenied(string description, AssumeRoleRequest kwargs)
        {
            return await PollUntil(
                () => Error(() => sts.AssumeRoleAsync(
                    With(kwargs, r =>
                    {
                        r.RoleArn = roleArn;
                        r.RoleSessionName = FidelityContext.UniqueName("sim2real-behav-sess-");
                    }))),
                e => e.Code != Succeeded && !transient.Contains(e.Code),
                timeoutS: 60,
                intervalS: 3.0,
                description: description);
        }

        var callerArn = (await sts.GetCallerIdentityAsync(new GetCallerIdentityRequest())).Arn;
        var denied = $"User: {callerArn} is not authorized to perform: sts:AssumeRole on resource: {roleArn}";

        var (codeMissing, messageMissing) = await PollUntilDenied(
            "trust policy denies AssumeRole with no ExternalId",
            new AssumeRoleRequest());
        Ensure(codeMissing == "AccessDenied", Py.Repr(codeMissing));
        Ensure(messageMissing == denied, messageMissing ?? "");

        var (codeWrong, messageWrong) = await PollUntilDenied(
            "trust policy denies AssumeRole with the wrong ExternalId",
            new AssumeRoleRequest { ExternalId = "not-the-right-id" });
        Ensure(codeWrong == "AccessDenied", Py.Repr(codeWrong));
        Ensure(messageWrong == denied, messageWrong ?? "");

        // Positive control: without it, a target that denies EVERY AssumeRole (a broken trust
        // evaluator, or a role that was never really created) would pass both denial assertions.
        // The matching ExternalId must be accepted and return real session credentials.
        await WaitRoleAssumable(roleArn, assumeKwargs: new AssumeRoleRequest { ExternalId = expectedExternalId });
        var allowed = await sts.AssumeRoleAsync(new AssumeRoleRequest
        {
            RoleArn = roleArn,
            RoleSessionName = FidelityContext.UniqueName("sim2real-behav-sess-"),
            ExternalId = expectedExternalId,
        });
        Ensure(allowed.Credentials is not null, Py.Repr(allowed));
        Ensure(!string.IsNullOrEmpty(allowed.Credentials.AccessKeyId), Py.Repr(allowed.Credentials));
    }
}
