// Translated from behavioral/iam/check_creator_boundary_condition_create_role_without_required_boundary_denied.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Amazon.IdentityManagement;
using Amazon.IdentityManagement.Model;
using Amazon.Runtime;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.IamFidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Iam;

/// <summary>iam.creator-boundary-condition-create-role-without-required-boundary-denied</summary>
[Category("AwsEvaluationSuite")]
public sealed class CreatorBoundaryConditionCreateRoleWithoutRequiredBoundaryDenied
{
    private const string Check = "creator-boundary-condition-create-role-without-required-boundary-denied";

    private static readonly List<Tag> Tags = [new Tag { Key = "sim2real", Value = Check }];
    private static readonly string Trust = Dumps(new JsonObject
    {
        ["Version"] = "2012-10-17",
        ["Statement"] = new JsonArray(new JsonObject
        {
            ["Effect"] = "Allow",
            ["Principal"] = new JsonObject { ["Service"] = "lambda.amazonaws.com" },
            ["Action"] = "sts:AssumeRole",
        }),
    });

    private static readonly Regex Details = new Regex(@"\. Go to (?<href>\S+) for complete details, or call the GetRequestAuthorizationDetails API with the following authorization id: (?<ident>[0-9a-z]{16,64})\Z", RegexOptions.CultureInvariant);

    /// <summary>
    /// A creator whose own permissions boundary allows iam:CreateRole only with a named boundary is refused
    /// AccessDenied for a role without it: no role appears, and adding the boundary succeeds.
    /// </summary>
    [Test]
    [DisplayName("iam.creator-boundary-condition-create-role-without-required-boundary-denied")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var iam = ctx.Iam;
        var prefix = $"/{FidelityContext.UniqueName("sim2real-cbr-")}/";

        async Task<string> Policy(string stem, JsonNode? statements)
        {
            var name = FidelityContext.UniqueName(stem);
            var arn = (await iam.CreatePolicyAsync(new CreatePolicyRequest
            {
                PolicyName = name,
                PolicyDocument = Dumps(new JsonObject { ["Version"] = "2012-10-17", ["Statement"] = statements?.DeepClone() }),
                Tags = Tags,
            })).Policy.Arn;
            ctx.OnCleanup(Teardown(() => iam.DeletePolicyAsync(new DeletePolicyRequest { PolicyArn = arn }), "NoSuchEntity"));
            Ensure(Py.FullMatch($@"arn:[^:]+:iam::{ctx.Account}:policy/{Regex.Escape(name)}", arn).Success, $"CreatePolicy gave Arn {Py.Repr(arn)}");
            return arn;
        }

        var mandated = await Policy(
            "sim2real-cbr-mandated-",
            new JsonArray(new JsonObject { ["Effect"] = "Allow", ["Action"] = "logs:CreateLogGroup", ["Resource"] = "*" }));
        var ownLimit = await Policy(
            "sim2real-cbr-limit-",
            new JsonArray(
                new JsonObject
                {
                    ["Effect"] = "Allow",
                    ["Action"] = "iam:CreateRole",
                    ["Resource"] = "*",
                    ["Condition"] = new JsonObject { ["StringEquals"] = new JsonObject { ["iam:PermissionsBoundary"] = mandated } },
                },
                new JsonObject { ["Effect"] = "Allow", ["Action"] = new JsonArray("iam:TagRole", "iam:ListRoleTags"), ["Resource"] = "*" }));

        var maker = FidelityContext.UniqueName("sim2real-cbr-maker-");
        var makerArn = (await iam.CreateUserAsync(new CreateUserRequest { UserName = maker, PermissionsBoundary = ownLimit, Tags = Tags })).User.Arn;
        ctx.OnCleanup(Teardown(() => iam.DeleteUserAsync(new DeleteUserRequest { UserName = maker }), "NoSuchEntity"));
        Ensure(
            Py.FullMatch($@"arn:[^:]+:iam::{ctx.Account}:user/{Regex.Escape(maker)}", makerArn).Success,
            $"CreateUser gave Arn {Py.Repr(makerArn)}");
        var partition = makerArn.Split(":").ToList()[1];
        await iam.PutUserPolicyAsync(new PutUserPolicyRequest
        {
            UserName = maker,
            PolicyName = "sim2real-cbr-roles",
            PolicyDocument = Dumps(new JsonObject
            {
                ["Version"] = "2012-10-17",
                ["Statement"] = new JsonArray(
                    new JsonObject
                    {
                        ["Effect"] = "Allow",
                        ["Action"] = "iam:CreateRole",
                        ["Resource"] = $"arn:{partition}:iam::{ctx.Account}:role{prefix}*",
                    },
                    new JsonObject { ["Effect"] = "Allow", ["Action"] = new JsonArray("iam:TagRole", "iam:ListRoleTags"), ["Resource"] = "*" }),
            }),
        });
        ctx.OnCleanup(Teardown(
            () => iam.DeleteUserPolicyAsync(new DeleteUserPolicyRequest { UserName = maker, PolicyName = "sim2real-cbr-roles" }),
            "NoSuchEntity"));
        var pair = (await iam.CreateAccessKeyAsync(new CreateAccessKeyRequest { UserName = maker })).AccessKey;
        ctx.OnCleanup(Teardown(
            () => iam.DeleteAccessKeyAsync(new DeleteAccessKeyRequest { UserName = maker, AccessKeyId = pair.AccessKeyId }),
            "NoSuchEntity"));
        var asMaker = ctx.IamClient(credentials: new BasicAWSCredentials(pair.AccessKeyId, pair.SecretAccessKey));

        var good = FidelityContext.UniqueName("sim2real-cbr-good-");
        var bare = FidelityContext.UniqueName("sim2real-cbr-bare-");

        foreach (var name in new[] { good, bare })
        {
            ctx.OnCleanup(() => DropRole(iam, name));
        }

        // Positive control: a role carrying the mandated boundary.
        await Settled(
            ctx,
            () => asMaker.CreateRoleAsync(new CreateRoleRequest
            {
                RoleName = good,
                Path = prefix,
                AssumeRolePolicyDocument = Trust,
                PermissionsBoundary = mandated,
                Tags = Tags,
            }));
        var goodView = (await Role(iam, good)).PermissionsBoundary.PermissionsBoundaryArn;
        Ensure(goodView == mandated, $"the control role's boundary reads {Py.Repr(goodView)}");

        // Break one thing: the same request with no PermissionsBoundary.
        var (code, message) = await Refused(() => KeyLag(() => asMaker.CreateRoleAsync(new CreateRoleRequest
        {
            RoleName = bare,
            Path = prefix,
            AssumeRolePolicyDocument = Trust,
            Tags = Tags,
        })));
        Ensure(code == "AccessDenied", $"CreateRole without the mandated boundary answered {Py.Repr(code)}");
        var opening = $"User: {makerArn} is not authorized to perform: iam:CreateRole on resource: arn:{partition}:iam::{ctx.Account}:role{prefix}{bare} because no permissions boundary allows the iam:CreateRole action";
        var expected = opening + Pointer(message);
        Ensure((code, message) == ("AccessDenied", expected), $"CreateRole without the mandated boundary answered {Py.Repr((code, message))}");
        var missing = await Refused(() => iam.GetRoleAsync(new GetRoleRequest { RoleName = bare }));
        Ensure(
            missing == ("NoSuchEntity", $"The role with name {bare} cannot be found."),
            $"the refused role should not exist; GetRole answered {Py.Repr(missing)}");

        // Restore: the identical role name with the mandated boundary is created.
        await KeyLag(() => asMaker.CreateRoleAsync(new CreateRoleRequest
        {
            RoleName = bare,
            Path = prefix,
            AssumeRolePolicyDocument = Trust,
            PermissionsBoundary = mandated,
            Tags = Tags,
        }));
        var bareView = await Role(iam, bare);
        var bareBoundary = bareView.PermissionsBoundary.PermissionsBoundaryArn;
        Ensure(
            (bareView.Path, bareBoundary) == (prefix, mandated),
            $"the restored role reads path {Py.Repr(bareView.Path)} and boundary {Py.Repr(bareBoundary)}");
    }

    /// <summary>
    /// (code, message) for a call that must be refused; acceptance raises.
    /// </summary>
    private static Task<(string Code, string Message)> Refused<T>(Func<Task<T>> call) =>
        IamFidelity.Error(call, reply => $"the call should have been refused; it returned {Py.Repr(reply)}");

    /// <summary>
    /// Trailing text of an IAM access denial, checked by structure: an https IAM console link whose
    /// fragment and closing id are one authorization id.
    /// </summary>
    private static string Pointer(string message)
    {
        var hit = Py.Search(Details, message ?? "");
        Ensure(hit.Success, $"the denial carries no authorization pointer: {Py.Repr(message)}");
        var ident = hit.Groups["ident"].Value;
        var href = new Uri(hit.Groups["href"].Value);
        var host = href.Host.Split('.');
        Ensure(
            (href.Scheme, host.ElementAtOrDefault(1), href.AbsolutePath) == ("https", "console", "/iam/home"),
            $"the denial links {Py.Repr(hit.Groups["href"].Value)}");
        Ensure(
            href.Fragment == $"#/authorization-details/{ident}",
            $"the link's fragment {Py.Repr(href.Fragment)} names another authorization than {Py.Repr(ident)}");
        Ensure(
            href.Query == $"?region={host[0]}",
            $"the link's region and console host differ: {Py.Repr(hit.Groups["href"].Value)}");
        return $". Go to {hit.Groups["href"].Value} for complete details, or call the GetRequestAuthorizationDetails API with the following authorization id: {ident}";
    }

    /// <summary>
    /// `call()` with bounded retries while a fresh key or grant has not reached every reader.
    /// </summary>
    private static async Task<T> Settled<T>(FidelityContext ctx, Func<Task<T>> call)
    {
        double? left = ctx.TimeLeftSeconds;
        var end = FidelityTime.Monotonic() + (left is null ? 120.0 : Math.Max(10.0, Math.Min(120.0, left!.Value - 90.0)));
        var delay = 1.0;

        foreach (var _ in Enumerable.Range(0, 10))
        {
            try
            {
                return await call();
            }
            catch (AmazonServiceException exc)
            {
                if (exc.ErrorCode is not ("InvalidClientTokenId" or "AccessDenied"))
                {
                    throw;
                }

                if (FidelityTime.Monotonic() > end)
                {
                    throw;
                }
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(delay));
            delay = Math.Min(delay * 2, 16.0);
        }

        throw Fail("the creator's credentials never became effective in 10 tries");
    }

    /// <summary>
    /// GetRole of a role just created, retried a bounded number of times while it is unseen.
    /// </summary>
    private static async Task<Role> Role(AmazonIdentityManagementServiceClient iam, string name)
    {
        foreach (var attempt in Enumerable.Range(0, 10))
        {
            try
            {
                return (await iam.GetRoleAsync(new GetRoleRequest { RoleName = name })).Role;
            }
            catch (AmazonServiceException exc)
            {
                if (exc.ErrorCode != "NoSuchEntity" || attempt == 9)
                {
                    throw;
                }
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(Math.Min(Math.Pow(2.0, attempt), 8.0)));
        }

        throw Fail($"role {Py.Repr(name)} never became readable");
    }

    private static async Task DropRole(AmazonIdentityManagementServiceClient iam, string name)
    {
        try
        {
            await iam.DeleteRoleAsync(new DeleteRoleRequest { RoleName = name });
        }
        catch (AmazonServiceException exc)
        {
            if (exc.ErrorCode != "NoSuchEntity")
            {
                throw;
            }
        }
    }

    /// <summary>
    /// `call()`, retried a bounded number of times while IAM still reports the new key unknown or denies
    /// without naming a reason, as it does before the caller's policies have settled.
    /// </summary>
    private static async Task<T> KeyLag<T>(Func<Task<T>> call)
    {
        foreach (var attempt in Enumerable.Range(0, 10))
        {
            try
            {
                return await call();
            }
            catch (AmazonServiceException exc)
            {
                var err = exc;
                var unsettled = err.ErrorCode == "InvalidClientTokenId" || (err.ErrorCode == "AccessDenied" && !err.Message.Contains(" because ", StringComparison.Ordinal));

                if (!unsettled || attempt == 9)
                {
                    throw;
                }
            }

            await FidelityTime.Delay(TimeSpan.FromSeconds(Math.Min(Math.Pow(2.0, attempt), 16.0)));
        }

        throw Fail("the new access key was never accepted");
    }
}
