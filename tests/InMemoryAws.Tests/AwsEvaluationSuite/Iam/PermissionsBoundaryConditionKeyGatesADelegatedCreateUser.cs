// Translated from behavioral/iam/check_permissions_boundary_condition_key_gates_a_delegated_create_user.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Amazon.IdentityManagement;
using Amazon.IdentityManagement.Model;
using Amazon.Runtime;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.IamFidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Iam;

/// <summary>iam.permissions-boundary-condition-key-gates-a-delegated-create-user</summary>
[Category("AwsEvaluationSuite")]
public sealed class PermissionsBoundaryConditionKeyGatesADelegatedCreateUser
{
    private const string Check = "permissions-boundary-condition-key-gates-a-delegated-create-user";

    private const string Delegation = "sim2real-behav-boundary-gated-delegation";
    private static readonly List<Tag> Mark = [new Tag { Key = "sim2real", Value = Check }];

    // IAM ends a denial with a pointer to a per-request authorization id, given twice (in a console URL
    // and on its own); every other character is graded.
    private const string AuthzTail = "\\. Go to https://[a-z0-9-]+\\.console\\.aws\\.amazon\\.com/iam/home\\?region=[a-z0-9-]+#/authorization-details/(\\w+) for complete details, or call the GetRequestAuthorizationDetails API with the following authorization id: \\1";

    /// <summary>
    /// A delegated CreateUser conditioned on iam:PermissionsBoundary succeeds only with the required
    /// boundary: omitting it or naming a decoy fails with AccessDenied and the exact message, the same call
    /// with the required boundary then succeeds, and the policies report usage counts of 2 and 0.
    /// </summary>
    [Test]
    [DisplayName("iam.permissions-boundary-condition-key-gates-a-delegated-create-user")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var iam = ctx.Iam;

        var requiredArn = await BoundaryPolicy(ctx, iam, "sim2real-pbcond-required-", "iam:GetUser");
        var decoyArn = await BoundaryPolicy(ctx, iam, "sim2real-pbcond-decoy-", "iam:ListAccessKeys");
        Ensure(
            requiredArn != decoyArn,
            $"the two boundary policies must be distinct for the condition to discriminate; both resolved to {Py.Repr(requiredArn)}");

        var admin = FidelityContext.UniqueName("sim2real-pbcond-admin-");
        await iam.CreateUserAsync(new CreateUserRequest { UserName = admin, Path = "/", Tags = Mark });
        ctx.OnCleanup(() => iam.DeleteUserAsync(new DeleteUserRequest { UserName = admin }));
        var adminArn = (await iam.GetUserAsync(new GetUserRequest { UserName = admin })).User.Arn;
        var account = adminArn.Split(":").ToList()[4];

        // Every user this delegated admin may create lives under one generated path, so the grant names
        // no resource the check does not create, and the blast radius is this run's own prefix.
        var scopePath = $"/{FidelityContext.UniqueName("sim2real-pbcond-")}/";
        var creatable = $"arn:aws:iam::{account}:user{scopePath}*";

        // Unconditioned: gives a credential/grant-propagation control that does not depend
        // on the claim under test.
        // Tags=_MARK on the CreateUser calls below makes iam:TagUser (and, per AWS's own
        // policy-authoring convention, iam:ListUserTags alongside it) a DEPENDENT action on
        // the same request (simulate_principal_policy agrees): granting only
        // iam:CreateUser leaves iam:TagUser implicitDeny and every call below AccessDenied
        // regardless of the boundary, which would misattribute the refusal to the condition
        // under test. Unlike iam:CreateUser, iam:TagUser/iam:ListUserTags do NOT support
        // resource-level scoping to a user ARN pattern -- the identical Resource=creatable
        // pattern that matches for CreateUser left both implicitDeny; only Resource="*"
        // made them match. Unconditioned, like ReadSelf: this is dependency plumbing the
        // request needs to go through at all, not the security property under test, which
        // remains gated solely by CreateOnlyWithRequiredBoundary's Condition.
        await iam.PutUserPolicyAsync(new PutUserPolicyRequest
        {
            UserName = admin,
            PolicyName = Delegation,
            PolicyDocument = Dumps(new JsonObject
            {
                ["Version"] = "2012-10-17",
                ["Statement"] = new JsonArray(
                    new JsonObject { ["Sid"] = "ReadSelf", ["Effect"] = "Allow", ["Action"] = "iam:GetUser", ["Resource"] = adminArn },
                    new JsonObject
                    {
                        ["Sid"] = "CreateOnlyWithRequiredBoundary",
                        ["Effect"] = "Allow",
                        ["Action"] = "iam:CreateUser",
                        ["Resource"] = creatable,
                        ["Condition"] = new JsonObject { ["StringEquals"] = new JsonObject { ["iam:PermissionsBoundary"] = requiredArn } },
                    },
                    new JsonObject
                    {
                        ["Sid"] = "TagOnCreate",
                        ["Effect"] = "Allow",
                        ["Action"] = new JsonArray("iam:TagUser", "iam:ListUserTags"),
                        ["Resource"] = "*",
                    }),
            }),
        });
        ctx.OnCleanup(() => iam.DeleteUserPolicyAsync(new DeleteUserPolicyRequest { UserName = admin, PolicyName = Delegation }));

        var key = (await iam.CreateAccessKeyAsync(new CreateAccessKeyRequest { UserName = admin })).AccessKey;
        ctx.OnCleanup(() => iam.DeleteAccessKeyAsync(new DeleteAccessKeyRequest { UserName = admin, AccessKeyId = key.AccessKeyId }));
        var asAdmin = ctx.IamClient(credentials: new BasicAWSCredentials(key.AccessKeyId, key.SecretAccessKey));

        var ready = await Poll(
            () => Outcome(() => asAdmin.GetUserAsync(new GetUserRequest { UserName = admin })),
            o => o == "OK",
            BudgetS(ctx, 90.0),
            intervalS: 3,
            description: "the unconditioned iam:GetUser grant becomes effective for the minted key");
        Ensure(
            ready == "OK",
            $"the delegated admin's unconditioned grant must work before any CreateUser refusal is attributed to the boundary condition; expected 'OK', got {Py.Repr(ready)}");

        var compliant = FidelityContext.UniqueName("sim2real-pbcond-ok-");
        var omitted = FidelityContext.UniqueName("sim2real-pbcond-omit-");
        var wrong = FidelityContext.UniqueName("sim2real-pbcond-wrong-");

        foreach (var name in new[] { compliant, omitted, wrong })
        {
            ctx.OnCleanup(() => DropUser(iam, name));
        }

        // --- Positive control: the request that satisfies the Condition.
        var made = await Poll(
            () => Outcome(() => asAdmin.CreateUserAsync(new CreateUserRequest
            {
                UserName = compliant,
                Path = scopePath,
                PermissionsBoundary = requiredArn,
                Tags = Mark,
            })),
            o => o is "OK" or "EntityAlreadyExists",
            BudgetS(ctx, 90.0),
            intervalS: 3,
            description: "the conditioned iam:CreateUser grant takes effect for the required boundary");
        Ensure(
            made is "OK" or "EntityAlreadyExists",
            $"the request attaches exactly the boundary the Condition names, so the real signed CreateUser must succeed; expected 'OK', got {Py.Repr(made)}");
        // An independent read, through a different operation, at the destination.
        var stored = (await iam.GetUserAsync(new GetUserRequest { UserName = compliant })).User;
        Ensure(
            stored.PermissionsBoundary.PermissionsBoundaryArn == requiredArn,
            $"the created user must carry the required boundary as read back by GetUser: expected {Py.Repr(requiredArn)}, got {Py.Repr(stored.PermissionsBoundary)}");

        // --- Break exactly one thing (A): the boundary parameter is OMITTED. Nothing else changes.
        var (noBoundary, noBoundaryMessage) = await Rejected(() => asAdmin.CreateUserAsync(new CreateUserRequest
        {
            UserName = omitted,
            Path = scopePath,
            Tags = Mark,
        }));
        Ensure(
            noBoundary == "AccessDenied",
            $"CreateUser without a PermissionsBoundary fails the StringEquals Condition, so the real signed call must be refused with exactly AccessDenied; got {Py.Repr(noBoundary)} -- an emulator that never exposes the parameter as a condition key creates an UNBOUNDED user here");
        var expected = ExpectedDenial(noBoundaryMessage, CreateUserDenial(adminArn, account, scopePath, omitted));
        Ensure(noBoundaryMessage == expected, $"expected message {Py.Repr(expected)}, got {Py.Repr(noBoundaryMessage)}");
        await AssertAbsent(iam, omitted, "the boundary-less CreateUser was refused");

        // --- Break exactly one thing (B): a DIFFERENT, real, attachable boundary. This separates
        // "the condition is evaluated" from "the parameter is merely required to be present".
        var (wrongBoundary, wrongBoundaryMessage) = await Rejected(() => asAdmin.CreateUserAsync(new CreateUserRequest
        {
            UserName = wrong,
            Path = scopePath,
            PermissionsBoundary = decoyArn,
            Tags = Mark,
        }));
        Ensure(
            wrongBoundary == "AccessDenied",
            $"the decoy boundary {Py.Repr(decoyArn)} is a valid attachable policy but is not the ARN the Condition names, so the call must be refused with exactly AccessDenied; got {Py.Repr(wrongBoundary)} -- an emulator that only checks the parameter is PRESENT passes the omitted case and fails here");
        expected = ExpectedDenial(wrongBoundaryMessage, CreateUserDenial(adminArn, account, scopePath, wrong));
        Ensure(wrongBoundaryMessage == expected, $"expected message {Py.Repr(expected)}, got {Py.Repr(wrongBoundaryMessage)}");
        await AssertAbsent(iam, wrong, "the wrong-boundary CreateUser was refused");

        // --- Restore: the SAME user name that was just refused, with the one field corrected.
        var repaired = await Poll(
            () => Outcome(() => asAdmin.CreateUserAsync(new CreateUserRequest
            {
                UserName = omitted,
                Path = scopePath,
                PermissionsBoundary = requiredArn,
                Tags = Mark,
            })),
            o => o is "OK" or "EntityAlreadyExists",
            BudgetS(ctx, 90.0),
            intervalS: 3,
            description: "the refused user name is creatable once the required boundary is supplied");
        Ensure(
            repaired is "OK" or "EntityAlreadyExists",
            $"the identical CreateUser differing only by the corrected PermissionsBoundary must now succeed, proving the refusals were the Condition's doing and not a blanket CreateUser denial; expected 'OK', got {Py.Repr(repaired)}");
        var repairedView = (await iam.GetUserAsync(new GetUserRequest { UserName = omitted })).User;
        Ensure(
            repairedView.PermissionsBoundary.PermissionsBoundaryArn == requiredArn,
            $"the repaired user must carry the required boundary: expected {Py.Repr(requiredArn)}, GetUser reported {Py.Repr(repairedView.PermissionsBoundary)}");

        // --- Server-side accounting agrees, and the expected numbers are DERIVED from what this check
        // did rather than pinned: both policies were created by this run, so nothing else can be
        // using them as a boundary. Two users ended up bounded by the required policy (the
        // compliant one and the repaired one) and zero by the decoy.
        var decoyUses = (await iam.GetPolicyAsync(new GetPolicyRequest { PolicyArn = decoyArn })).Policy.PermissionsBoundaryUsageCount!.Value;
        Ensure(
            decoyUses == 0,
            $"the two refused CreateUser calls must have left no trace, so the decoy policy's PermissionsBoundaryUsageCount must be exactly 0; got {Py.Repr(decoyUses)}");
        var requiredUses = (await iam.GetPolicyAsync(new GetPolicyRequest { PolicyArn = requiredArn })).Policy.PermissionsBoundaryUsageCount!.Value;
        Ensure(
            requiredUses == 2,
            $"exactly the two users this check successfully created are bounded by the required policy, so its PermissionsBoundaryUsageCount must be exactly 2; got {Py.Repr(requiredUses)}");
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
    /// `"OK"` on success, else the AWS error code. `"OK"` is a truthy sentinel no AWS error code can equal,
    /// and every caller either feeds it to `_poll` (which RAISES on timeout, so a target that never
    /// converges cannot pass) or asserts it against an exact expected value. Refusals asserted WITHOUT a
    /// preceding poll go through `_rejected`, which raises on an unexpected success.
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
    /// (code, message) of a call real AWS MUST refuse; an unexpected SUCCESS raises.
    /// </summary>
    private static Task<(string Code, string Message)> Rejected<T>(Func<Task<T>> fn) =>
        IamFidelity.Error(fn, result => $"real AWS refuses this call, but it SUCCEEDED and returned {Py.Repr(result)}");

    /// <summary>
    /// `head` followed by the authorization-details pointer that ends `message`: the pointer's region and
    /// per-request authorization id are the only parts read back from it.
    /// </summary>
    private static string ExpectedDenial(string message, string head)
    {
        var found = Py.Search(AuthzTail + @"\Z", message ?? "");
        return head + (found.Success ? found.Value : ". Go to <authorization-details pointer>");
    }

    /// <summary>
    /// IAM's exact implicit-deny message for a CreateUser the caller's policy does not allow.
    /// </summary>
    private static string CreateUserDenial(string callerArn, string account, string path, string user)
    {
        return $"User: {Py.Str(callerArn)} is not authorized to perform: iam:CreateUser on resource: arn:aws:iam::{Py.Str(account)}:user{Py.Str(path)}{Py.Str(user)} because no identity-based policy allows the iam:CreateUser action";
    }

    /// <summary>
    /// Bounded retry with a deadline. RAISES on timeout -- never returns its last value on failure. IAM
    /// replicates a fresh access key and a fresh inline policy per-replica and reports neither as
    /// effective, so a grant becoming usable is genuinely asynchronous; a wait that gives up is the only
    /// honest way to express it.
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
    /// A real, attachable managed policy usable as a permissions boundary. Created, not assumed.
    /// </summary>
    private static async Task<string> BoundaryPolicy(FidelityContext ctx, AmazonIdentityManagementServiceClient iam, string prefix, JsonNode? action)
    {
        var arn = (await iam.CreatePolicyAsync(new CreatePolicyRequest
        {
            PolicyName = FidelityContext.UniqueName(prefix),
            PolicyDocument = Dumps(new JsonObject
            {
                ["Version"] = "2012-10-17",
                ["Statement"] = new JsonArray(new JsonObject { ["Effect"] = "Allow", ["Action"] = action?.DeepClone(), ["Resource"] = "*" }),
            }),
            Description = $"sim2real {Check}",
            Tags = Mark,
        })).Policy.Arn;
        ctx.OnCleanup(() => iam.DeletePolicyAsync(new DeletePolicyRequest { PolicyArn = arn }));
        return arn;
    }

    /// <summary>
    /// Effect-absent, two ways: the refused user is neither gettable nor listable.
    /// </summary>
    private static async Task AssertAbsent(AmazonIdentityManagementServiceClient iam, string user, string why)
    {
        var (code, message) = await Rejected(() => iam.GetUserAsync(new GetUserRequest { UserName = user }));
        Ensure(code == "NoSuchEntity", $"{Py.Str(why)}, so GetUser on {Py.Repr(user)} must report exactly NoSuchEntity; got {Py.Repr(code)}");
        var expected = $"The user with name {user} cannot be found.";
        Ensure(message == expected, $"expected message {Py.Repr(expected)}, got {Py.Repr(message)}");
        List<string> listed = [];

        await foreach (var page in iam.Paginators.ListUsers(new ListUsersRequest()).Responses)
        {
            listed.AddRange((page.Users ?? []).Select(u => u.UserName));
        }

        Ensure(
            !listed.Contains(user),
            $"{Py.Str(why)}, so {Py.Repr(user)} must not appear in the paginated ListUsers result; it did, among {listed.Count} users");
    }

    /// <summary>
    /// Teardown-only: a refused CreateUser leaves nothing, so tolerate an already-absent user. Scoped to
    /// the exact names this check generated -- never a prefix sweep, which would take out concurrent runs.
    /// </summary>
    private static async Task DropUser(AmazonIdentityManagementServiceClient iam, string user)
    {
        try
        {
            await iam.DeleteUserPermissionsBoundaryAsync(new DeleteUserPermissionsBoundaryRequest { UserName = user });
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
            await iam.DeleteUserAsync(new DeleteUserRequest { UserName = user });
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
