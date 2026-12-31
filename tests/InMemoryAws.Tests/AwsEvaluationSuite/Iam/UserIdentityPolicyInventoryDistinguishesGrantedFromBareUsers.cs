// Translated from behavioral/iam/check_user_identity_policy_inventory_distinguishes_granted_from_bare_users.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 8105249).
using System.Text.Json.Nodes;
using System.Xml.Linq;
using Amazon.IdentityManagement;
using Amazon.IdentityManagement.Model;
using Amazon.Runtime;
using InMemoryAws.Http;
using static InMemoryAws.Tests.AwsEvaluationSuite.FidelityAssert;
using static InMemoryAws.Tests.AwsEvaluationSuite.IamFidelity;

namespace InMemoryAws.Tests.AwsEvaluationSuite.Iam;

/// <summary>iam.user-identity-policy-inventory-distinguishes-granted-from-bare-users</summary>
[Category("AwsEvaluationSuite")]
public sealed class UserIdentityPolicyInventoryDistinguishesGrantedFromBareUsers
{
    /// <summary>
    /// For a bare user ListAttachedUserPolicies, ListUserPolicies and ListGroupsForUser each return a
    /// present, empty list; for a granted control user they return exactly the managed policy, inline
    /// policy and group it was given.
    /// </summary>
    [Test]
    [DisplayName("iam.user-identity-policy-inventory-distinguishes-granted-from-bare-users")]
    [Timeout(FidelityContext.HangTimeoutMilliseconds)]
    public async Task Run(CancellationToken cancellationToken)
    {
        await using var ctx = new FidelityContext(FidelityContext.BudgetMilliseconds, cancellationToken);
        var iam = ctx.Iam;
        var (bare, _) = await MintUser(ctx, iam, "sim2real-bap-stg-");
        var (granted, _) = await MintUser(ctx, iam, "sim2real-bap-granted-");

        var group = FidelityContext.UniqueName("sim2real-bap-grp-");
        await iam.CreateGroupAsync(new CreateGroupRequest { GroupName = group });
        ctx.OnCleanup(() => Quiet(() => iam.DeleteGroupAsync(new DeleteGroupRequest { GroupName = group })));
        await iam.AddUserToGroupAsync(new AddUserToGroupRequest { GroupName = group, UserName = granted });
        ctx.OnCleanup(() => Quiet(() => iam.RemoveUserFromGroupAsync(new RemoveUserFromGroupRequest { GroupName = group, UserName = granted })));
        var managed = "arn:aws:iam::aws:policy/AmazonS3ReadOnlyAccess";
        await iam.AttachUserPolicyAsync(new AttachUserPolicyRequest { UserName = granted, PolicyArn = managed });
        await iam.PutUserPolicyAsync(new PutUserPolicyRequest
        {
            UserName = granted,
            PolicyName = "inline-read",
            PolicyDocument = Dumps(new JsonObject
            {
                ["Version"] = "2012-10-17",
                ["Statement"] = new JsonArray(new JsonObject { ["Effect"] = "Allow", ["Action"] = "s3:ListAllMyBuckets", ["Resource"] = "*" }),
            }),
        });

        async Task<JsonNode?> Inventory(string user)
        {
            var att = await iam.ListAttachedUserPoliciesAsync(new ListAttachedUserPoliciesRequest { UserName = user });
            var inl = await iam.ListUserPoliciesAsync(new ListUserPoliciesRequest { UserName = user });
            var grp = await iam.ListGroupsForUserAsync(new ListGroupsForUserRequest { UserName = user });
            // The .NET SDK answers null for an empty list, so whether its member was sent is read off the wire.
            foreach (var (action, member) in new[]
            {
                ("ListAttachedUserPolicies", "AttachedPolicies"), ("ListUserPolicies", "PolicyNames"), ("ListGroupsForUser", "Groups"),
            })
            {
                var (_, text) = await PostForm(ctx, AwsServiceType.Iam, $"Action={action}&Version=2010-05-08&UserName={user}");
                Ensure(FindText(XElement.Parse(text), member) is not null, $"each list call must carry its member even when empty; got {text}");
            }

            return new JsonObject
            {
                ["attached"] = JsonList((att.AttachedPolicies ?? []).Select(p => new JsonArray(p.PolicyName, p.PolicyArn))),
                ["inline"] = JsonList((inl.PolicyNames ?? []).Select(n => (JsonNode?)n)),
                ["groups"] = JsonList((grp.Groups ?? []).Select(g => (JsonNode?)g.GroupName)),
            };
        }

        var gotBare = await Inventory(bare);
        Ensure(
            Py.Equal(gotBare, new JsonObject { ["attached"] = new JsonArray(), ["inline"] = new JsonArray(), ["groups"] = new JsonArray() }),
            $"the bare user holds nothing; its inventory came back {Py.Repr(gotBare)}");
        var gotGranted = await Inventory(granted);
        Ensure(
            Py.Equal(
                gotGranted,
                new JsonObject
                {
                    ["attached"] = new JsonArray((JsonNode?)ToJson(("AmazonS3ReadOnlyAccess", managed))),
                    ["inline"] = new JsonArray((JsonNode?)"inline-read"),
                    ["groups"] = new JsonArray((JsonNode?)group),
                }),
            $"control: the granted user's inventory came back {Py.Repr(gotGranted)}");
    }

    /// <summary>
    /// Teardown: tolerate the entity already being gone (the user teardown also detaches).
    /// </summary>
    private static async Task Quiet(Func<Task> fn)
    {
        try
        {
            await fn();
        }
        catch (AmazonServiceException exc)
        {
            if (exc.ErrorCode != "NoSuchEntity")
            {
                throw new FidelityAssertionException($"{exc.Message}", exc);
            }
        }
    }

    /// <summary>
    /// Create one IAM user and register its teardown immediately. Returns (name, arn).
    /// </summary>
    private static async Task<(string, string)> MintUser(FidelityContext ctx, AmazonIdentityManagementServiceClient iam, string prefix)
    {
        var name = FidelityContext.UniqueName(prefix);
        var arn = (await iam.CreateUserAsync(new CreateUserRequest { UserName = name })).User.Arn;
        ctx.OnCleanup(() => DropUser(iam, name));
        return (name, arn);
    }

    /// <summary>
    /// Teardown: everything that makes DeleteUser raise DeleteConflict goes first.
    /// </summary>
    private static async Task DropUser(AmazonIdentityManagementServiceClient iam, string name)
    {
        try
        {
            foreach (var k in ((await iam.ListAccessKeysAsync(new ListAccessKeysRequest { UserName = name })).AccessKeyMetadata ?? []))
            {
                await iam.DeleteAccessKeyAsync(new DeleteAccessKeyRequest { UserName = name, AccessKeyId = k.AccessKeyId });
            }

            foreach (var p in ((await iam.ListUserPoliciesAsync(new ListUserPoliciesRequest { UserName = name })).PolicyNames ?? []))
            {
                await iam.DeleteUserPolicyAsync(new DeleteUserPolicyRequest { UserName = name, PolicyName = p });
            }

            foreach (var p in ((await iam.ListAttachedUserPoliciesAsync(new ListAttachedUserPoliciesRequest { UserName = name })).AttachedPolicies ?? []))
            {
                await iam.DetachUserPolicyAsync(new DetachUserPolicyRequest { UserName = name, PolicyArn = p.PolicyArn });
            }

            foreach (var g in ((await iam.ListGroupsForUserAsync(new ListGroupsForUserRequest { UserName = name })).Groups ?? []))
            {
                await iam.RemoveUserFromGroupAsync(new RemoveUserFromGroupRequest { GroupName = g.GroupName, UserName = name });
            }

            await iam.DeleteUserAsync(new DeleteUserRequest { UserName = name });
        }
        catch (AmazonServiceException exc)
        {
            if (exc.ErrorCode != "NoSuchEntity")
            {
                throw new FidelityAssertionException($"iam user {name}: {exc.Message}", exc);
            }
        }
    }
}
