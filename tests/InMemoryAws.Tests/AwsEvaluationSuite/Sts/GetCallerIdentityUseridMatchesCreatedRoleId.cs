// Translated from behavioral/sts/check_get_caller_identity_userid_matches_created_role_id.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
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

/// <summary>sts.get-caller-identity-userid-matches-created-role-id</summary>
[Category("AwsEvaluationSuite")]
public sealed class GetCallerIdentityUseridMatchesCreatedRoleId
{
    private const string Succeeded = "<call succeeded>";

    /// <summary>
    /// GetCallerIdentity in an assumed-role session returns UserId == &lt;RoleId&gt;:&lt;SessionName&gt;
    /// and Arn == arn:aws:sts::&lt;acct&gt;:assumed-role/&lt;RoleName&gt;/&lt;SessionName&gt;, checked
    /// against the RoleId that CreateRole actually minted.
    /// </summary>
    [Test]
    [DisplayName("sts.get-caller-identity-userid-matches-created-role-id")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);

        var sts = ctx.Sts;

        // fn()'s error code, or `_SUCCEEDED` (a value no error code can equal) on success.
        async Task<string> ErrorCode(Func<Task> fn)
        {
            try
            {
                await fn();
            }
            catch (AmazonServiceException exc)
            {
                return exc.ErrorCode;
            }

            return Succeeded;
        }

        // Bounded poll to a condition. Raises on deadline miss -- never a bare sleep.
        async Task<T> Poll<T>(Func<Task<T>> probe, Func<T, bool> predicate, double timeoutS, double intervalS = 3.0, string description = "condition")
        {
            var deadline = FidelityTime.Monotonic() + timeoutS;

            while (true)
            {
                var last = await probe();

                if (predicate(last))
                {
                    return last;
                }

                if (FidelityTime.Monotonic() >= deadline)
                {
                    throw Fail($"{description} not reached within {timeoutS}s (last observed: {Py.Repr(last)})");
                }

                await FidelityTime.Delay(TimeSpan.FromSeconds(intervalS));
            }
        }

        async Task WaitCredsActive(Credentials creds)
        {
            // GetCallerIdentity requires no permissions, so it is the one safe liveness probe for a
            // session whose permissions are deliberately narrow.
            var probe = ctx.StsClient(credentials: creds);
            await Poll(
                () => ErrorCode(() => probe.GetCallerIdentityAsync(new GetCallerIdentityRequest())),
                c => c == Succeeded,
                timeoutS: 120.0,
                intervalS: 2.0,
                description: "temporary credentials became active");
        }

        GetCallerIdentityResponse? identityCache = null;

        async Task<GetCallerIdentityResponse?> Identity()
        {
            if (identityCache is null)
            {
                identityCache = await sts.GetCallerIdentityAsync(new GetCallerIdentityRequest());
            }

            return identityCache;
        }

        async Task<string> AccountId()
        {
            return (await Identity())!.Account;
        }

        List<IamTag> TagsKv()
        {
            return [new IamTag { Key = "sim2real:managed", Value = "true" }, new IamTag { Key = "sim2real:prefix", Value = "sim2real-behav" }];
        }

        async Task<JsonNode?> TrustRoot(object? condition = null, List<string>? actions = null)
        {
            JsonNode? stmt = new JsonObject
            {
                ["Effect"] = "Allow",
                ["Principal"] = new JsonObject { ["AWS"] = $"arn:aws:iam::{await AccountId()}:root" },
                ["Action"] = actions is not null ? ToJson(actions) : new JsonArray((JsonNode?)"sts:AssumeRole"),
            };

            if (condition is not null)
            {
                stmt!["Condition"] = ToJson(condition);
            }

            return new JsonObject { ["Version"] = "2012-10-17", ["Statement"] = new JsonArray((JsonNode?)stmt?.DeepClone()) };
        }

        async Task DropRole(AmazonIdentityManagementServiceClient iam, string roleName)
        {
            // Attached and inline policies both block delete_role, so remove them first.
            await foreach (var page in iam.Paginators.ListAttachedRolePolicies(new ListAttachedRolePoliciesRequest { RoleName = roleName }).Responses)
            {
                foreach (var pol in (page.AttachedPolicies ?? []))
                {
                    await iam.DetachRolePolicyAsync(new DetachRolePolicyRequest { RoleName = roleName, PolicyArn = pol.PolicyArn });
                }
            }

            await foreach (var page in iam.Paginators.ListRolePolicies(new ListRolePoliciesRequest { RoleName = roleName }).Responses)
            {
                foreach (var pname in (page.PolicyNames ?? []))
                {
                    await iam.DeleteRolePolicyAsync(new DeleteRolePolicyRequest { RoleName = roleName, PolicyName = pname });
                }
            }

            await iam.DeleteRoleAsync(new DeleteRoleRequest { RoleName = roleName });
            await Poll(
                () => ErrorCode(() => iam.GetRoleAsync(new GetRoleRequest { RoleName = roleName })),
                c => c == "NoSuchEntity",
                timeoutS: 60.0,
                intervalS: 2.0,
                description: $"role {roleName} disappeared");
        }

        // Create a role, register its teardown at creation, and return (name, arn, id).
        async Task<(string, string, string)> CreateRole(AmazonIdentityManagementServiceClient iam, JsonNode? trustPolicy, JsonNode? inlinePolicy = null, int maxSessionDuration = 3600)
        {
            var roleName = FidelityContext.UniqueName("sim2real-behav-sts-role-");
            var created = (await iam.CreateRoleAsync(new CreateRoleRequest
            {
                RoleName = roleName,
                AssumeRolePolicyDocument = Dumps(trustPolicy),
                MaxSessionDuration = maxSessionDuration,
                Tags = TagsKv(),
            })).Role;
            ctx.OnCleanup(() => DropRole(iam, roleName));

            if (inlinePolicy is not null)
            {
                await iam.PutRolePolicyAsync(new PutRolePolicyRequest
                {
                    RoleName = roleName,
                    PolicyName = "sim2real-behav-inline",
                    PolicyDocument = Dumps(inlinePolicy),
                });
            }

            return (roleName, created.Arn, created.RoleId);
        }

        // Returns the AssumeRole response dict on success, or the error CODE string on failure -- so `result ==
        // "AccessDenied"` simultaneously proves the specific code AND that no credentials were issued.
        async Task<object?> TryAssume(AmazonSecurityTokenServiceClient client, string roleArn, string sessionName, AssumeRoleRequest kw)
        {
            try
            {
                return await client.AssumeRoleAsync(
                    With(kw, r =>
                    {
                        r.RoleArn = roleArn;
                        r.RoleSessionName = sessionName;
                    }));
            }
            catch (AmazonServiceException exc)
            {
                return exc.ErrorCode;
            }
        }

        async Task<object?> WaitAssumable(AmazonSecurityTokenServiceClient client, string roleArn, string sessionName, AssumeRoleRequest kw)
        {
            // Trust-policy propagation makes the first AssumeRole fail for seconds; negatives run
            // only after this positive control so propagation lag cannot pass as a refusal.
            return await Poll(
                () => TryAssume(client, roleArn, sessionName, kw),
                r => r is AssumeRoleResponse,
                timeoutS: 180.0,
                intervalS: 3.0,
                description: $"role {roleArn} became assumable");
        }

        string Sess()
        {
            return FidelityContext.UniqueName("sim2real-behav-sess-");
        }

        var iam = ctx.Iam;

        var account = await AccountId();
        var (roleName, roleArn, roleId) = await CreateRole(iam, await TrustRoot());

        Ensure(
            roleId.StartsWith("AROA", StringComparison.Ordinal),
            $"CreateRole must mint a unique role id in the AROA class; got {Py.Repr(roleId)}");

        var sessionName = Sess();
        var resp = await WaitAssumable(sts, roleArn, sessionName, new AssumeRoleRequest());

        var aru = ((AssumeRoleResponse)resp!).AssumedRoleUser;
        var expectedArn = $"arn:aws:sts::{account}:assumed-role/{roleName}/{sessionName}";
        var expectedUid = $"{roleId}:{sessionName}";

        Ensure(aru.Arn == expectedArn, $"AssumeRole.AssumedRoleUser.Arn must be {Py.Repr(expectedArn)}; got {Py.Repr(aru.Arn)}");
        Ensure(
            aru.AssumedRoleId == expectedUid,
            $"AssumeRole.AssumedRoleUser.AssumedRoleId must be '<RoleId>:<SessionName>' built from the RoleId CreateRole returned, i.e. {Py.Repr(expectedUid)}; got {Py.Repr(aru.AssumedRoleId)}");

        // Structure only: never assert on the secret access key or session token value.
        var creds = ((AssumeRoleResponse)resp!).Credentials;
        Ensure(
            creds.AccessKeyId.StartsWith("ASIA", StringComparison.Ordinal),
            $"a temporary AssumeRole access key id must be in the ASIA class; got prefix {Py.Repr(Py.Head(creds.AccessKeyId, 4))}");
        Ensure(
            creds.SecretAccessKey is not null && !string.IsNullOrEmpty(creds.SecretAccessKey),
            "AssumeRole must return a non-empty SecretAccessKey (value deliberately not asserted)");
        Ensure(
            creds.SessionToken is not null && !string.IsNullOrEmpty(creds.SessionToken),
            "AssumeRole must return a non-empty SessionToken (value deliberately not asserted)");

        await WaitCredsActive(creds);
        var derived = ctx.StsClient(credentials: creds);

        async Task<object?> IdentityOrCode()
        {
            try
            {
                return await derived.GetCallerIdentityAsync(new GetCallerIdentityRequest());
            }
            catch (AmazonServiceException exc)
            {
                return exc.ErrorCode;
            }
        }

        var identity = await Poll(
            IdentityOrCode,
            r => r is GetCallerIdentityResponse,
            timeoutS: 120.0,
            intervalS: 2.0,
            description: "GetCallerIdentity in the assumed-role session returned");

        Ensure(((GetCallerIdentityResponse)identity!).Account == account, Py.Repr((((GetCallerIdentityResponse)identity!).Account, account)));
        Ensure(
            ((GetCallerIdentityResponse)identity!).Arn == expectedArn,
            $"GetCallerIdentity in an assumed-role session must return the sts assumed-role ARN {Py.Repr(expectedArn)}, not the iam role ARN; got {Py.Repr(((GetCallerIdentityResponse)identity!).Arn)}");
        Ensure(
            ((GetCallerIdentityResponse)identity!).Arn != roleArn,
            $"GetCallerIdentity must NOT echo the role's iam ARN back as the caller identity: {Py.Repr(((GetCallerIdentityResponse)identity!).Arn)} == {Py.Repr(roleArn)}");
        Ensure(
            ((GetCallerIdentityResponse)identity!).UserId == expectedUid,
            $"GetCallerIdentity.UserId in an assumed-role session must be '<RoleId>:<SessionName>' = {Py.Repr(expectedUid)}; got {Py.Repr(((GetCallerIdentityResponse)identity!).UserId)}");
    }
}
