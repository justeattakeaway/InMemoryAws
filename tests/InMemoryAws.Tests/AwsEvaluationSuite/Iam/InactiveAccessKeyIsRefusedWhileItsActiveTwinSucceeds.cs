// Translated from behavioral/iam/check_inactive_access_key_is_refused_while_its_active_twin_succeeds.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Text.Json.Nodes;
using Amazon.IdentityManagement;
using Amazon.IdentityManagement.Model;
using Amazon.Runtime;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.IamFidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Iam;

/// <summary>iam.inactive-access-key-is-refused-while-its-active-twin-succeeds</summary>
[Category("AwsEvaluationSuite")]
public sealed class InactiveAccessKeyIsRefusedWhileItsActiveTwinSucceeds
{
    private const string Check = "inactive-access-key-is-refused-while-its-active-twin-succeeds";

    private const string PolicyName = "sim2real-behav-keystate-self-read";
    private static readonly List<Tag> Mark = [new Tag { Key = "sim2real", Value = Check }];

    /// <summary>
    /// Of two keys on one user, the Active one signs successfully while the Inactive one is refused with
    /// InvalidClientTokenId; activating it makes the same request succeed, and UpdateAccessKey on a deleted
    /// key id fails with NoSuchEntity.
    /// </summary>
    [Test]
    [DisplayName("iam.inactive-access-key-is-refused-while-its-active-twin-succeeds")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var iam = ctx.Iam;

        var user = FidelityContext.UniqueName("sim2real-keystate-user-");
        await iam.CreateUserAsync(new CreateUserRequest { UserName = user, Path = "/", Tags = Mark });
        ctx.OnCleanup(() => iam.DeleteUserAsync(new DeleteUserRequest { UserName = user }));
        var userArn = (await iam.GetUserAsync(new GetUserRequest { UserName = user })).User.Arn;

        await iam.PutUserPolicyAsync(new PutUserPolicyRequest
        {
            UserName = user,
            PolicyName = PolicyName,
            PolicyDocument = Dumps(new JsonObject
            {
                ["Version"] = "2012-10-17",
                ["Statement"] = new JsonArray(new JsonObject
                {
                    ["Effect"] = "Allow",
                    ["Action"] = new JsonArray("iam:GetUser", "iam:ListUserTags"),
                    ["Resource"] = userArn,
                }),
            }),
        });
        ctx.OnCleanup(() => iam.DeleteUserPolicyAsync(new DeleteUserPolicyRequest { UserName = user, PolicyName = PolicyName }));

        var live = (await iam.CreateAccessKeyAsync(new CreateAccessKeyRequest { UserName = user })).AccessKey;
        ctx.OnCleanup(() => DropKey(iam, user, live.AccessKeyId));
        var frozen = (await iam.CreateAccessKeyAsync(new CreateAccessKeyRequest { UserName = user })).AccessKey;
        ctx.OnCleanup(() => DropKey(iam, user, frozen.AccessKeyId));
        Ensure(
            live.AccessKeyId != frozen.AccessKeyId,
            $"the two keys must be distinct for the twin comparison to mean anything; both are {Py.Repr(live.AccessKeyId)}");

        // Deactivated before it is ever used: signature validation can lag a revocation, so the refusal
        // under test is the key's initial state rather than a revocation that has to propagate.
        await iam.UpdateAccessKeyAsync(new UpdateAccessKeyRequest { UserName = user, AccessKeyId = frozen.AccessKeyId, Status = "Inactive" });

        var statuses = await KeyStatuses(iam, user);
        Ensure(
            Py.Equal(statuses, new Dictionary<string, string> { [live.AccessKeyId] = "Active", [frozen.AccessKeyId] = "Inactive" }),
            $"the control plane must report exactly one Active key and one Inactive key before their signing behaviour is compared: expected {{{Py.Repr(live.AccessKeyId)}: 'Active', {Py.Repr(frozen.AccessKeyId)}: 'Inactive'}}, the paginated ListAccessKeys reports {Py.Repr(statuses)}");

        var asLive = ctx.IamClient(credentials: new BasicAWSCredentials(live.AccessKeyId, live.SecretAccessKey));
        var asFrozen = ctx.IamClient(credentials: new BasicAWSCredentials(frozen.AccessKeyId, frozen.SecretAccessKey));

        var ok = await Poll(
            () => Outcome(() => asLive.GetUserAsync(new GetUserRequest { UserName = user })),
            o => o == "OK",
            timeoutS: 90,
            intervalS: 3,
            description: "the Active key becomes usable for the granted iam:GetUser");
        Ensure(
            ok == "OK",
            $"the Active key holds a grant for iam:GetUser on its own user, so the real signed call must succeed; expected 'OK', got {Py.Repr(ok)}");

        var (refused, refusedMsg) = await RejectedCode(() => asFrozen.GetUserAsync(new GetUserRequest { UserName = user }));
        Ensure(
            refused == "InvalidClientTokenId",
            $"the second key is Inactive, so the byte-identical signed request must be refused with exactly InvalidClientTokenId -- an AUTHENTICATION failure, not AccessDenied; got {Py.Repr(refused)}. An emulator that stores Status without consulting it in its signer accepts this request, and one that answers AccessDenied is misclassifying a credential problem as an authorization problem");
        Ensure(
            refusedMsg == "The security token included in the request is invalid.",
            $"the Inactive key's refusal must carry AWS's exact InvalidClientTokenId message; got {Py.Repr(refusedMsg)}");
        var unaffected = await Outcome(() => asLive.GetUserAsync(new GetUserRequest { UserName = user }));
        Ensure(
            unaffected == "OK",
            $"the Active twin must still work immediately after the Inactive key was refused, so the refusal was scoped to that one credential; expected 'OK', got {Py.Repr(unaffected)}");

        await iam.UpdateAccessKeyAsync(new UpdateAccessKeyRequest { UserName = user, AccessKeyId = frozen.AccessKeyId, Status = "Active" });
        var nowActive = await KeyStatuses(iam, user);
        Ensure(
            nowActive[frozen.AccessKeyId] == "Active",
            $"the key must observably be Active before its effect is asserted: ListAccessKeys reports {Py.Repr(nowActive)}");
        var thawed = await Poll(
            () => Outcome(() => asFrozen.GetUserAsync(new GetUserRequest { UserName = user })),
            o => o == "OK",
            timeoutS: 90,
            intervalS: 3,
            description: "activating the second key makes the previously refused request succeed");
        Ensure(
            thawed == "OK",
            $"activating the key must make the byte-identical request that was just refused succeed, proving the refusal was the Status field's doing; expected 'OK', got {Py.Repr(thawed)}");

        await iam.DeleteAccessKeyAsync(new DeleteAccessKeyRequest { UserName = user, AccessKeyId = frozen.AccessKeyId });
        var after = await KeyStatuses(iam, user);
        Ensure(
            Py.Equal(after, new Dictionary<string, string> { [live.AccessKeyId] = "Active" }),
            $"after deleting the second key the paginated ListAccessKeys must report exactly the surviving Active key: expected {{{Py.Repr(live.AccessKeyId)}: 'Active'}}, got {Py.Repr(after)}");
        var (dead, deadMsg) = await RejectedCode(() => iam.UpdateAccessKeyAsync(new UpdateAccessKeyRequest
        {
            UserName = user,
            AccessKeyId = frozen.AccessKeyId,
            Status = "Inactive",
        }));
        Ensure(
            dead == "NoSuchEntity",
            $"UpdateAccessKey demonstrably worked on this key id moments ago, so after the delete it must fail with exactly NoSuchEntity rather than succeeding against a ghost; got {Py.Repr(dead)}");
        var expectedDead = $"The Access Key with id {frozen.AccessKeyId} cannot be found.";
        Ensure(
            deadMsg == expectedDead,
            $"UpdateAccessKey on the deleted key id must carry AWS's exact NoSuchEntity message {Py.Repr(expectedDead)}; got {Py.Repr(deadMsg)}");
    }

    /// <summary>
    /// `"OK"` on success, else the AWS error code.
    /// </summary>
    private static async Task<string> Outcome(Func<Task> fn)
    {
        try
        {
            await fn();
        }
        catch (AmazonServiceException exc)
        {
            return exc.ErrorCode ?? "NO_ERROR_CODE";
        }

        return "OK";
    }

    /// <summary>
    /// `(code, message)` of a call that must be refused; an unexpected success raises.
    /// </summary>
    private static Task<(string Code, string Message)> RejectedCode<T>(Func<Task<T>> fn) =>
        IamFidelity.Error(fn, result => $"real AWS refuses this call, but it SUCCEEDED and returned {Py.Repr(result)}");

    /// <summary>
    /// Bounded retry with a deadline; raises on timeout. A newly created or activated key becomes usable
    /// asynchronously.
    /// </summary>
    private static async Task<T> Poll<T, T2>(Func<Task<T>> probe, Func<T, bool> predicate, double timeoutS, double intervalS, T2 description)
    {
        var deadline = FidelityTime.Monotonic() + timeoutS;
        var last = await probe();

        while (!predicate(last))
        {
            if (FidelityTime.Monotonic() >= deadline)
            {
                throw Fail($"{Py.Str(description)} did not happen within {timeoutS}s; last observation {Py.Repr(last)}");
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(intervalS));
            last = await probe();
        }

        return last;
    }

    /// <summary>
    /// {AccessKeyId: Status} for the user, paginated.
    /// </summary>
    private static async Task<Dictionary<string, string>> KeyStatuses(AmazonIdentityManagementServiceClient iam, string user)
    {
        var outValue = new Dictionary<string, string>();

        await foreach (var page in iam.Paginators.ListAccessKeys(new ListAccessKeysRequest { UserName = user }).Responses)
        {
            foreach (var meta in (page.AccessKeyMetadata ?? []))
            {
                outValue[meta.AccessKeyId] = meta.Status.Value;
            }
        }

        return outValue;
    }

    /// <summary>
    /// Teardown: the body deletes one key itself, so tolerate it already being gone.
    /// </summary>
    private static async Task DropKey(AmazonIdentityManagementServiceClient iam, string user, string accessKeyId)
    {
        try
        {
            await iam.DeleteAccessKeyAsync(new DeleteAccessKeyRequest { UserName = user, AccessKeyId = accessKeyId });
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
