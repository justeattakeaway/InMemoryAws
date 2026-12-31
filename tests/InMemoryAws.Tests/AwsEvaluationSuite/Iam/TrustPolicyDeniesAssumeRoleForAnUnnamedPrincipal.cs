// Translated from behavioral/iam/check_trust_policy_denies_assume_role_for_an_unnamed_principal.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Text.Json.Nodes;
using Amazon.IdentityManagement;
using Amazon.IdentityManagement.Model;
using Amazon.Runtime;
using Amazon.SecurityToken;
using Amazon.SecurityToken.Model;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.IamFidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Iam;

/// <summary>iam.trust-policy-denies-assume-role-for-an-unnamed-principal</summary>
[Category("AwsEvaluationSuite")]
public sealed class TrustPolicyDeniesAssumeRoleForAnUnnamedPrincipal
{
    private const string MayAssume = "sim2real-behav-trust-may-assume";

    /// <summary>
    /// A trust policy is evaluated against the caller: the user it names assumes the role first, then a
    /// second user with an identical identity policy is refused with AccessDenied and its exact message.
    /// </summary>
    [Test]
    [DisplayName("iam.trust-policy-denies-assume-role-for-an-unnamed-principal")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var iam = ctx.Iam;
        var sts = ctx.Sts;
        var accountId = (await sts.GetCallerIdentityAsync(new GetCallerIdentityRequest())).Account;

        // The role ARN is derived before the role exists, so both identity policies can name it and be
        // byte-identical: the trust policy is then the only thing that differs between the two users.
        var role = FidelityContext.UniqueName("sim2real-behav-trust-role-");
        var roleArn = $"arn:aws:iam::{accountId}:role/{role}";

        var named = FidelityContext.UniqueName("sim2real-behav-trust-named-");
        var other = FidelityContext.UniqueName("sim2real-behav-trust-other-");
        var asNamed = await Mint(ctx, iam, named, roleArn);
        var asOther = await Mint(ctx, iam, other, roleArn);
        var namedArn = (await iam.GetUserAsync(new GetUserRequest { UserName = named })).User.Arn;

        JsonNode? namedDoc = Document((await iam.GetUserPolicyAsync(new GetUserPolicyRequest { UserName = named, PolicyName = MayAssume })).PolicyDocument);
        JsonNode? otherDoc = Document((await iam.GetUserPolicyAsync(new GetUserPolicyRequest { UserName = other, PolicyName = MayAssume })).PolicyDocument);
        Ensure(
            Py.Equal(namedDoc, otherDoc),
            $"the two identity policies must be identical so the trust policy is the ONLY possible cause of a difference; got {Py.Repr(namedDoc)} vs {Py.Repr(otherDoc)}");

        var createdArn = await CreateRoleWhenPrincipalResolves(
            iam,
            role,
            Dumps(new JsonObject
            {
                ["Version"] = "2012-10-17",
                ["Statement"] = new JsonArray(new JsonObject
                {
                    ["Effect"] = "Allow",
                    ["Principal"] = new JsonObject { ["AWS"] = namedArn },
                    ["Action"] = "sts:AssumeRole",
                }),
            }),
            BudgetS(ctx, 90.0));
        ctx.OnCleanup(() => iam.DeleteRoleAsync(new DeleteRoleRequest { RoleName = role }));
        Ensure(
            createdArn == roleArn,
            $"the derived ARN the identity policies name must be the role's real ARN: derived {Py.Repr(roleArn)}, created {Py.Repr(createdArn)}");

        // --- Positive control FIRST. IAM exposes no API reporting a trust policy as effective, so the
        // wait is the bounded AccessDenied retry itself.
        var deadline = FidelityTime.Monotonic() + 90.0;
        AssumeRoleResponse? session = null;
        string? last = null;

        while (session is null)
        {
            try
            {
                session = await asNamed.AssumeRoleAsync(new AssumeRoleRequest { RoleArn = roleArn, RoleSessionName = "sim2real-behav-trust-named" });
            }
            catch (AmazonServiceException exc)
            {
                last = exc.ErrorCode;
                Ensure(
                    FidelityTime.Monotonic() < deadline,
                    $"the user NAMED in the trust policy must be able to assume {Py.Repr(roleArn)}; still failing with {Py.Repr(last)} after 90s -- an emulator that denies both users would pass the negative below vacuously, which is why this leg gates it");
                await FidelityTime.Delay(TimeSpan.FromSeconds(3.0));
            }
        }

        var assumed = session!.AssumedRoleUser.Arn;
        Ensure(
            assumed.StartsWith($"arn:aws:sts::{accountId}:assumed-role/{role}/", StringComparison.Ordinal),
            $"the named user's session must be an assumed-role principal for {Py.Repr(role)}; got {Py.Repr(assumed)}");

        // --- Break exactly one thing: the signer. Same request, same target role, same identity policy.
        var (denied, message) = await Error(() => asOther.AssumeRoleAsync(new AssumeRoleRequest
        {
            RoleArn = roleArn,
            RoleSessionName = "sim2real-behav-trust-other",
        }));
        Ensure(
            denied == "AccessDenied",
            $"{Py.Repr(other)} is not named in the trust policy, so its identical AssumeRole must be refused with exactly AccessDenied; got {Py.Repr(denied)} -- an identity policy alone confers nothing when the resource-based trust policy does not name the caller");
        var expected = $"User: arn:aws:iam::{accountId}:user/{other} is not authorized to perform: sts:AssumeRole on resource: {roleArn}";
        Ensure(message == expected, $"expected message {Py.Repr(expected)}, got {Py.Repr(message)}");

        // --- The named user still succeeds AFTER the denial: the refusal is principal-specific, not a
        // shared rate limit or a poisoned cache. Bounded poll rather than a single shot, because IAM
        // replicates both policies per-replica and reports neither as effective; it still raises if
        // the named user never recovers, which is the failure this leg exists to catch.
        async Task<bool> NamedAssumes()
        {
            try
            {
                await asNamed.AssumeRoleAsync(new AssumeRoleRequest { RoleArn = roleArn, RoleSessionName = "sim2real-behav-trust-named-again" });
            }
            catch (AmazonServiceException exc)
            {
                if (exc.ErrorCode != "AccessDenied")
                {
                    throw;
                }

                return false;
            }

            return true;
        }

        var again = await Poll(
            NamedAssumes,
            ok => ok,
            BudgetS(ctx, 90.0),
            intervalS: 3,
            description: "the named user can still assume the role after the other user's denial");
        Ensure(again == true, "the named user must still be able to assume the role after the other user's denial");
    }

    /// <summary>
    /// A poll's timeout, bounded by the runner's remaining time so the poll fails with its own message.
    /// </summary>
    private static double BudgetS(FidelityContext ctx, double capS)
    {
        double? left = ctx.TimeLeftSeconds;
        return Math.Max(1.0, Math.Min(capS, (left ?? capS) - 5.0));
    }

    /// <summary>
    /// Call fn(); return the (code, message) of the ClientError it raises. A success raises.
    /// </summary>
    private static Task<(string Code, string Message)> Error<T>(Func<Task<T>> fn) =>
        IamFidelity.Error(fn, result => $"expected a ClientError, but the call SUCCEEDED and returned {Py.Repr(result)}");

    private static async Task<T> Poll<T>(Func<Task<T>> probe, Func<T, bool> predicate, double timeoutS, double intervalS, string description)
    {
        var deadline = FidelityTime.Monotonic() + timeoutS;
        var last = await probe();

        while (!predicate(last))
        {
            if (FidelityTime.Monotonic() >= deadline)
            {
                throw Fail($"{description} not reached within {timeoutS}s; last observation {Py.Repr(last)}");
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(intervalS));
            last = await probe();
        }

        return last;
    }

    /// <summary>
    /// An sts client signing AS the minted principal, on this target's endpoint and region.
    /// </summary>
    private static AmazonSecurityTokenServiceClient StsForCredentials(FidelityContext ctx, string accessKeyId, string secretAccessKey)
    {
        return ctx.StsClient(credentials: new BasicAWSCredentials(accessKeyId, secretAccessKey));
    }

    /// <summary>
    /// A trust policy naming a just-created user's ARN is rejected MalformedPolicyDocument until the user
    /// resolves, so the create is the bounded retry. Returns the role ARN.
    /// </summary>
    private static async Task<string> CreateRoleWhenPrincipalResolves(AmazonIdentityManagementServiceClient iam, string roleName, string trust, double timeoutS = 90.0, double intervalS = 3.0)
    {
        var deadline = FidelityTime.Monotonic() + timeoutS;
        string? last = null;

        while (true)
        {
            try
            {
                return (await iam.CreateRoleAsync(new CreateRoleRequest { RoleName = roleName, AssumeRolePolicyDocument = trust, Path = "/" })).Role.Arn;
            }
            catch (AmazonServiceException exc)
            {
                last = exc.ErrorCode;

                if (last != "MalformedPolicyDocument" || FidelityTime.Monotonic() >= deadline)
                {
                    throw;
                }

                await FidelityTime.Delay(TimeSpan.FromSeconds(intervalS));
            }
        }
    }

    /// <summary>
    /// A user holding an identity policy that permits sts:AssumeRole on role_arn, plus its key.
    /// </summary>
    private static async Task<AmazonSecurityTokenServiceClient> Mint(FidelityContext ctx, AmazonIdentityManagementServiceClient iam, string user, JsonNode? roleArn)
    {
        await iam.CreateUserAsync(new CreateUserRequest { UserName = user, Path = "/" });
        ctx.OnCleanup(() => iam.DeleteUserAsync(new DeleteUserRequest { UserName = user }));
        var document = Dumps(new JsonObject
        {
            ["Version"] = "2012-10-17",
            ["Statement"] = new JsonArray(new JsonObject
            {
                ["Effect"] = "Allow",
                ["Action"] = "sts:AssumeRole",
                ["Resource"] = roleArn?.DeepClone(),
            }),
        });
        await iam.PutUserPolicyAsync(new PutUserPolicyRequest { UserName = user, PolicyName = MayAssume, PolicyDocument = document });
        ctx.OnCleanup(() => iam.DeleteUserPolicyAsync(new DeleteUserPolicyRequest { UserName = user, PolicyName = MayAssume }));
        var key = (await iam.CreateAccessKeyAsync(new CreateAccessKeyRequest { UserName = user })).AccessKey;
        ctx.OnCleanup(() => iam.DeleteAccessKeyAsync(new DeleteAccessKeyRequest { UserName = user, AccessKeyId = key.AccessKeyId }));
        return StsForCredentials(ctx, key.AccessKeyId, key.SecretAccessKey);
    }
}
