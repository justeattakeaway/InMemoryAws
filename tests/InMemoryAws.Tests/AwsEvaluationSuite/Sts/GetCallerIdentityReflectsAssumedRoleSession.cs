// Translated from behavioral/sts/check_get_caller_identity_reflects_assumed_role_session.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Text.Json.Nodes;
using Amazon.IdentityManagement.Model;
using Amazon.Runtime;
using Amazon.SecurityToken.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.IamFidelity;
using IamTag = Amazon.IdentityManagement.Model.Tag;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Sts;

/// <summary>sts.get-caller-identity-reflects-assumed-role-session</summary>
[Category("AwsEvaluationSuite")]
public sealed class GetCallerIdentityReflectsAssumedRoleSession
{
    /// <summary>
    /// GetCallerIdentity in a session of a role this check assumes returns an Arn of
    /// arn:aws:sts::&lt;account&gt;:assumed-role/&lt;role&gt;/&lt;session&gt; and a UserId of
    /// &lt;roleId&gt;:&lt;session&gt;.
    /// </summary>
    [Test]
    [DisplayName("sts.get-caller-identity-reflects-assumed-role-session")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);

        var sts = ctx.Sts;

        var identity = await sts.GetCallerIdentityAsync(new GetCallerIdentityRequest());
        Ensure(identity.Account.All(char.IsAsciiDigit) && identity.Account.Length == 12, identity.Account);
        Ensure(identity.Arn.StartsWith("arn:aws:", StringComparison.Ordinal), identity.Arn);
        Ensure(identity.Arn.Contains($":{identity.Account}:", StringComparison.Ordinal), identity.Arn);
        Ensure(!string.IsNullOrEmpty(identity.UserId), "UserId must be populated");

        async Task<T> PollUntil<T>(Func<Task<T>> probe, Func<T, bool> predicate, double timeoutS, string description, double intervalS = 3.0)
        {
            var deadline = FidelityTime.Monotonic() + timeoutS;
            T last = default!;

            while (true)
            {
                last = await probe();

                if (predicate(last))
                {
                    return last;
                }

                if (FidelityTime.Monotonic() >= deadline)
                {
                    throw Fail($"{description} not reached within {timeoutS}s; last observed: {Py.Repr(last)}");
                }

                await FidelityTime.Delay(TimeSpan.FromSeconds(intervalS));
            }
        }

        var iam = ctx.Iam;
        var account = identity.Account;
        var roleName = FidelityContext.UniqueName("sim2real-behav-sts-role-");
        JsonNode? trustPolicy = new JsonObject
        {
            ["Version"] = "2012-10-17",
            ["Statement"] = new JsonArray(new JsonObject
            {
                ["Effect"] = "Allow",
                ["Principal"] = new JsonObject { ["AWS"] = $"arn:aws:iam::{account}:root" },
                ["Action"] = "sts:AssumeRole",
            }),
        };
        var roleArn = (await iam.CreateRoleAsync(new CreateRoleRequest
        {
            RoleName = roleName,
            AssumeRolePolicyDocument = Dumps(trustPolicy),
            Tags = [new IamTag { Key = "sim2real:managed", Value = "true" }],
        })).Role.Arn;

        async Task DropRole()
        {
            await iam.DeleteRoleAsync(new DeleteRoleRequest { RoleName = roleName });
        }

        ctx.OnCleanup(DropRole);

        var sessionName = FidelityContext.UniqueName("sim2real-behav-sess-");

        async Task<AssumeRoleResponse?> TryAssume()
        {
            try
            {
                return await sts.AssumeRoleAsync(new AssumeRoleRequest { RoleArn = roleArn, RoleSessionName = sessionName });
            }
            catch (Exception)
            {
                return null;
            }
        }

        var resp = await PollUntil(TryAssume, r => r is not null, timeoutS: 120, description: $"role {roleArn} became assumable");

        var derived = ctx.StsClient(credentials: resp!.Credentials);
        var assumedIdentity = await derived.GetCallerIdentityAsync(new GetCallerIdentityRequest());

        // arn:aws:sts::<acct>:assumed-role/<role-name>/<session-name>
        var arn = assumedIdentity.Arn;
        Ensure(
            arn.Contains(":assumed-role/", StringComparison.Ordinal),
            $"GetCallerIdentity in an assumed-role session must return an assumed-role ARN; got {Py.Repr(arn)}");
        var tail = arn.Split(":assumed-role/", 1 + 1).ToList()[1];
        Ensure(tail.Contains("/", StringComparison.Ordinal), $"assumed-role ARN must embed a session name: {arn}");
        var (gotRoleName, _, gotSessionName) = Py.Partition(tail, "/");
        Ensure((gotRoleName, gotSessionName) == (roleName, sessionName), $"expected assumed-role ARN for {roleName}/{sessionName}; got {arn}");
        Ensure(
            assumedIdentity.UserId.EndsWith($":{sessionName}", StringComparison.Ordinal),
            $"UserId {assumedIdentity.UserId} must be '<roleId>:{sessionName}'");
        Ensure(assumedIdentity.Account == account, Py.Repr(assumedIdentity));
    }
}
