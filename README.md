# InMemoryAws

[![NuGet](https://img.shields.io/nuget/v/InMemoryAws?logo=nuget&label=Latest&color=blue)](https://www.nuget.org/packages/InMemoryAws "Download InMemoryAws from NuGet")
[![build](https://github.com/justeattakeaway/InMemoryAws/actions/workflows/build.yml/badge.svg?branch=main&event=push)](https://github.com/justeattakeaway/InMemoryAws/actions/workflows/build.yml)

## Overview

This .NET library is intended to provide a simple in-memory drop-in replacement for the AWS SDK for SQS, SNS, EventBridge, DynamoDB, S3, IAM and STS, primarily for testing (but can be used for local development too).

It comes in two flavours that share the same in-memory cloud (`InMemoryAwsCloud`):

- **In-process** (`InMemoryAws` on NuGet) – hand the real AWS SDK clients an in-memory `HttpMessageHandler`, no network involved. This is the fastest option and the one to reach for in tests. It works with AWS SDK v4 and v3 (`3.7.x`), and depends on neither: you bring the SDK packages you use (see [Getting started](#getting-started)).
- **Standalone server** – a small native binary / container that speaks the AWS wire protocols over HTTP, with a dashboard, for local development or non-.NET consumers. See [Standalone server](#standalone-server).

> [!NOTE]
> **Coming from `LocalSqsSnsMessaging`?** The library was renamed `InMemoryAws` at v2.0.0, once it covered more than SQS and SNS. To move over:
>
> - Replace the `LocalSqsSnsMessaging` package with `InMemoryAws`. `LocalSqsSnsMessaging.AWSSDKv3` has no successor: `InMemoryAws` works with AWS SDK v3 and v4.
> - `InMemoryAws` no longer brings the AWS SDK with it: reference the `AWSSDK.*` packages your tests use, if your project doesn't already (see [Getting started](#getting-started)).
> - Change `using LocalSqsSnsMessaging;` to `using InMemoryAws;` (and the same for the sub-namespaces).
> - Rename `InMemoryAwsBus` to `InMemoryAwsCloud`. Its members are unchanged; only parameters that were named `bus` are now named `cloud`.
> - `InMemoryAwsHttpClientFactory` is now `InMemoryAwsSdkHttpClientFactory`, and `CreateAwsHttpClientFactory()` is `CreateAwsSdkHttpClientFactory()`, to make clear they are the AWS SDK's `Amazon.Runtime.HttpClientFactory`, not .NET's `IHttpClientFactory`. Like the `Create...Client()` methods, they are compiled into your project, so they are `internal` to it.
> - Resources are now regional (see [Regions](#regions)). The `Create...Client()` methods use the cloud's `CurrentRegion` (`us-east-1` unless you set it); to have a client in another region, pass it: `cloud.CreateSqsClient("eu-west-1")`. If your application's clients are configured for a region (say, `RegionEndpoint.EUWest1`) and your test wires them to the cloud, create the test's own clients in that region too, or set `CurrentRegion` to it, or they won't see the same queues and topics.
> - The server's container image is now `ghcr.io/justeattakeaway/inmemory-aws`, and its release binaries are named `inmemory-aws-<rid>`.

### What's emulated

| Service | Supported |
| --- | --- |
| **SQS** | Standard and FIFO queues, long polling, visibility timeouts, delays, message attributes, batch operations, redrive policies and dead-letter queues, message move tasks (redrive from a DLQ), fair queues (per-message-group deduplication), queue tags. |
| **SNS** | Topics (standard and FIFO), `sqs` and `http`/`https` subscriptions (and `email`/`email-json`, which stay pending confirmation), raw message delivery, [filter policies](#sns-filter-policies) on message attributes or the message body, [HTTP/S delivery](#sns-httphttps-subscriptions) with the confirmation handshake, retries and delivery policies, [subscription dead-letter queues](#sns-subscription-dead-letter-queues), topic attributes, permissions (explicit denies in topic policies are enforced) and tags. Mobile push platform applications and endpoints, and SMS settings, opt-outs and the SMS sandbox, are kept and answered for, but nothing is sent to a device or phone. |
| **EventBridge** | Event buses, rules with [event patterns](https://docs.aws.amazon.com/eventbridge/latest/userguide/eb-event-patterns.html), `PutEvents` routing to SQS (standard and FIFO), SNS and event bus targets, input transformers, target dead-letter queues, scheduled rules, archives and replays, connections and API destinations (HTTP calls through the cloud's `HttpClient`, with auth, rate limits and retries), global endpoints (replication without health-check failover), tags, `TestEventPattern`. See [EventBridge](#eventbridge). |
| **DynamoDB** | Tables with global and local secondary indexes, item reads and writes, condition, update, projection, filter and key-condition expressions (and the legacy `Expected`/`QueryFilter`/`AttributeUpdates` parameters), Query and Scan (paging, parallel scan), batches, transactions with idempotency tokens, PartiQL, DynamoDB Streams, time to live, on-demand backups and restores (including point in time), tags, resource policies, consumed capacity, vector indexes and `SearchVectors`. See [DynamoDB](#dynamodb). |
| **S3** | Buckets (general purpose and directory buckets), objects with metadata, ranges, conditional reads and writes, multipart uploads, copies, renames and appends, flexible checksums (CRC32, CRC32C, CRC64NVME, SHA-1, SHA-256), versioning and delete markers, listing (v1, v2, versions, uploads), tagging, Object Lock, ACLs and Object Ownership, bucket policies (explicit denies enforced) and Block Public Access, presigned URLs and POST uploads, CORS, website hosting, lifecycle, replication, default encryption and SSE-C, storage classes and restores, event notifications to SQS, SNS and EventBridge, S3 Metadata configurations, object annotations, and the bucket configurations S3 only stores (metrics, analytics, inventory, Intelligent-Tiering, logging, acceleration, request payment, ABAC). See [S3](#s3). |
| **IAM** | Users, groups, roles and instance profiles, managed policies with versions, inline policies, permissions boundaries, access keys, tags, over 400 of the policies AWS publishes, and policy evaluation for requests to every service. See [IAM and STS](#iam-and-sts). |
| **STS** | `AssumeRole` (trust policies, session policies, session tags, source identity, role chaining), `GetSessionToken`, `GetFederationToken`, `GetScopedCredentials`, `GetCallerIdentity` and `GetAccessKeyInfo`. |

SNS data protection policies, and subscriptions over other protocols (`sms`, `application`, `lambda`, `firehose`), throw `NotSupportedException`. DynamoDB operations for features of other services (S3 exports and imports, Kinesis destinations, auto scaling) answer `UnknownOperationException`. S3's `SelectObjectContent`, `WriteGetObjectResponse` (Object Lambda), `UpdateObjectEncryption` (KMS keys) and the deprecated metadata-table operations answer `NotImplemented`, as do the IAM and STS operations not listed above (MFA devices, login profiles, SAML and OIDC providers, the policy simulator, reports, ...).

## Why?

Why would you build this when LocalStack already exists, and is awesome?

One word: _Speed_ 🏎️️⚡⚡

While LocalStack is relatively quick, nothing is a replacement for in-memory operations, it means you can run your tests faster, and you can run them in parallel without worrying about port conflicts.

Don't take our word for it, here are our tests for this project at the time of writing, ran against this library and LocalStack (to verify correctness):
![Test run example](test-run-example.png)

> [!TIP]
> The LocalStack tests above were ran with the default behaviour of xUnit, which is to not run tests in parallel when a test collection is used.
> You can speed up this sort of test suite by fighting against xUnit's defaults (see [Meziantou.Xunit.ParallelTestFramework](https://github.com/meziantou/Meziantou.Xunit.ParallelTestFramework) for example) and getting tests to run in parallel.
> LocalStack has feature where if you pass an access key that looks like an account id, it will use this account for any resources created, this can help isolate tests from each other allowing them to run in parallel.

Additionally, some tests rely on the passage of time, but now with .NET's [`TimeProvider`](https://learn.microsoft.com/dotnet/api/system.timeprovider) you can control time in your tests, and travel through time like it's 1985, Great Scott!

## Getting started

Add the package, and the AWS SDK packages your code uses (any version from `3.7` on):

```bash
dotnet add package InMemoryAws
dotnet add package AWSSDK.SQS
```

`InMemoryAws` depends on no AWS SDK package. Instead, it adds a few small C# files to your project's compilation, one for each AWS SDK package the project references, so they compile against the SDK you have:

| Your project references | You get, on `InMemoryAwsCloud` |
| --- | --- |
| `AWSSDK.Core` (any of the below), on .NET or .NET Standard | `CreateAwsSdkHttpClientFactory()` and the `InMemoryAwsSdkHttpClientFactory` class (see [Integrating with an existing `HttpClientFactory`](#integrating-with-an-existing-httpclientfactory)) |
| `AWSSDK.SQS` | `CreateSqsClient()` |
| `AWSSDK.SimpleNotificationService` | `CreateSnsClient()` |
| `AWSSDK.EventBridge` | `CreateEventBridgeClient()` |
| `AWSSDK.DynamoDBv2` | `CreateDynamoDbClient()`, and on AWS SDK v3 `CreateDynamoDbStreamsClient()` |
| `AWSSDK.DynamoDBStreams` (AWS SDK v4) | `CreateDynamoDbStreamsClient()` |
| `AWSSDK.S3` | `CreateS3Client()` |
| `AWSSDK.IdentityManagement` | `CreateIamClient()` |
| `AWSSDK.SecurityToken` | `CreateStsClient()` |

Each `Create...Client()` also takes a region, and a callback for the rest of the client's config (see [Regions](#regions)), or the credentials to sign with (see [IAM and STS](#iam-and-sts)):

```csharp
using var sqs = cloud.CreateSqsClient("eu-west-1");
using var s3 = cloud.CreateS3Client("eu-west-2", config => config.Timeout = TimeSpan.FromSeconds(5));
```

The files are added by the package's MSBuild targets (`build/InMemoryAws.targets`), whichever way the SDK is referenced: directly, transitively, through `packages.config` or as a plain assembly reference. NuGet imports the targets (through `buildTransitive/`) into every project that gets `InMemoryAws`, whether it references the package itself or gets it through a project reference, such as a test project that references a shared test library; each of those projects that references the AWS SDK compiles its own copy. They need C# 7.3 or later, and are `internal` to your project. Your IDE sees them like any other file; they aren't copied into your source tree.

Set `InMemoryAwsSdkSources` to `false` in a project to leave them out:

```xml
<PropertyGroup>
  <InMemoryAwsSdkSources>false</InMemoryAwsSdkSources>
</PropertyGroup>
```

You need this in a project that can see the internals of another project with its own copy (the other has `InternalsVisibleTo` it): it sees both copies, and calls such as `CreateSqsClient()` are ambiguous (`CS0121`). Opt out the project that sees the other's internals; it then calls the other project's copy (see [Troubleshooting](#troubleshooting-the-build-integration)).

> [!NOTE]
> **.NET Framework** works too (tested on 4.8), with AWS SDK v3 or v4. The AWS SDK sends requests with `HttpWebRequest` there, not `HttpClient`, so it has no `HttpClientFactory`; instead each client `Create...Client()` makes has the HTTP handler in its request pipeline replaced with one that sends to the cloud. `CreateAwsSdkHttpClientFactory()`, which needs the SDK's `HttpClientFactory`, isn't available on .NET Framework.

### Without the build integration

A project that opts out, or that the build integration can't serve (VB, F#), can wire a client up with the same few lines the package adds, shown here in C#. The pieces they need ship in the library itself, with no AWS SDK dependency: `InMemoryAwsHttpMessageHandler` speaks one service's protocol, and `AwsServiceEndpoints` maps between the services and the names and URLs the AWS SDK uses for them.

```csharp
using Amazon.Runtime;
using Amazon.SQS;
using InMemoryAws;
using InMemoryAws.Http;

var cloud = new InMemoryAwsCloud();
using var sqs = new AmazonSQSClient(new AnonymousAWSCredentials(), new AmazonSQSConfig
{
    ServiceURL = AwsServiceEndpoints.GetServiceUrl(cloud, AwsServiceType.Sqs).AbsoluteUri,
    HttpClientFactory = new InMemoryAwsHttpClientFactory(cloud),
});

sealed class InMemoryAwsHttpClientFactory(InMemoryAwsCloud cloud) : HttpClientFactory
{
    public override HttpClient CreateHttpClient(IClientConfig config) =>
        AwsServiceEndpoints.TryGetServiceType(config.RegionEndpointServiceName, out var service)
            ? new HttpClient(new InMemoryAwsHttpMessageHandler(cloud, service))
            : throw new NotSupportedException($"InMemoryAws doesn't serve {config.RegionEndpointServiceName}.");
}
```

For a client in another region, use `AwsServiceEndpoints.GetServiceUrl("eu-west-1", AwsServiceType.Sqs)` as its `ServiceURL`. The package's own versions, under `build/sources/` in the package, add a fallback for other services and reuse one handler per service.

### Troubleshooting the build integration

**`'InMemoryAwsCloud' does not contain a definition for 'CreateSqsClient'` (`CS1061`).** `InMemoryAwsCloud` comes from the library, but `CreateSqsClient()` is compiled into each project that references `AWSSDK.SQS`, so the type can be there without the method. Check that the project:

- references the AWS SDK package for that service, itself or through another reference: there's a `Create...Client()` only for the service packages the project references;
- doesn't set `InMemoryAwsSdkSources` to `false`, itself or in a `Directory.Build.props`;
- gets `InMemoryAws` with its build assets: a project that gets it through a project reference gets nothing if that project references it with `PrivateAssets="all"`, or excludes `buildTransitive` from it;
- is a C# project: VB and F# projects get no sources (see [Without the build integration](#without-the-build-integration)).

**`The call is ambiguous between ... InMemoryAwsSdkExtensions.CreateSqsClient(...)` (`CS0121`), or, where it names the type, a `CS0436` warning about `InMemoryAwsSdkHttpClientFactory`.** The project sees two copies: its own, and that of a project whose internals it can see (`InternalsVisibleTo`), such as a shared test library with `InternalsVisibleTo` to its test projects. Set `InMemoryAwsSdkSources` to `false` in the project that sees the other's internals; it then uses the other project's copy, with the `Create...Client()` methods for the services that project references.

**Exposing the factory from a shared library.** `InMemoryAwsSdkHttpClientFactory` is `internal` to each project, like the rest of the copy, so a shared test library can't return it from a public member. Type the member as the AWS SDK's `Amazon.Runtime.HttpClientFactory`, which is all a client config needs:

```csharp
public Amazon.Runtime.HttpClientFactory CreateHttpClientFactory() => Cloud.CreateAwsSdkHttpClientFactory();
```

Making the copy `public` instead would put the shared library's copy next to the one each downstream project compiles, and every call would be ambiguous.

## Examples

### Basic Usage

Creating a topic, a queue, subscribing the queue to the topic, and sending a message to the topic, then receiving the message from the queue.

```csharp
using Amazon.SimpleNotificationService.Model;
using InMemoryAws;

var aws = new InMemoryAwsCloud();
using var sqs = aws.CreateSqsClient();
using var sns = aws.CreateSnsClient();

// Create a queue and a topic
var queueUrl = (await sqs.CreateQueueAsync("test-queue")).QueueUrl;
var topicArn = (await sns.CreateTopicAsync("test-topic")).TopicArn;
var queueArn = (await sqs.GetQueueAttributesAsync(queueUrl, ["QueueArn"])).Attributes["QueueArn"];

// Subscribe the queue to the topic
await sns.SubscribeAsync(new SubscribeRequest(topicArn, "sqs", queueArn)
{
    Attributes = new() { ["RawMessageDelivery"] = "true" }
});

// Send a message to the topic
await sns.PublishAsync(topicArn, "Hello, World!");

// Receive the message from the queue
var receiveMessageResponse = await sqs.ReceiveMessageAsync(queueUrl);
var message = receiveMessageResponse.Messages.Single();

Console.WriteLine(message.Body); // Hello, World!
```

### Time Travel

Creating a queue, sending a message to the queue with a delay, advancing time, and receiving the message from the queue.

```csharp
using Amazon.SQS.Model;
using InMemoryAws;
using Microsoft.Extensions.Time.Testing;

var timeProvider = new FakeTimeProvider(); // From `Microsoft.Extensions.TimeProvider.Testing` package

var aws = new InMemoryAwsCloud { TimeProvider = timeProvider};
using var sqs = aws.CreateSqsClient();
using var sns = aws.CreateSnsClient();

// Create a queue
var queueUrl = (await sqs.CreateQueueAsync("test-queue")).QueueUrl;

// Send a message to the topic
await sqs.SendMessageAsync(new SendMessageRequest(queueUrl, "Hello, World!")
{
    DelaySeconds = 30
});

// Receive the message from the queue
var firstReceiveMessageResponse = await sqs.ReceiveMessageAsync(queueUrl);
Console.WriteLine(firstReceiveMessageResponse.Messages.Count); // 0

// Advance time by 31 seconds
timeProvider.Advance(TimeSpan.FromSeconds(31));

// Receive the message from the queue
var secondReceiveMessageResponse = await sqs.ReceiveMessageAsync(queueUrl);
var message = secondReceiveMessageResponse.Messages.Single();

Console.WriteLine(message.Body); // Hello, World!
```

All actions in this library that depend on delays or timeouts use the `TimeProvider` to control time, so you can also take advantage of this feature with features like visibility timeouts.

### Regions

Queues, topics, event buses and DynamoDB tables are regional, as on AWS, and each S3 bucket is in the region it was created in. Each SDK request is served from the resources of the region it was signed for (or, unsigned, the region in its endpoint host, such as `sqs.eu-west-1.amazonaws.com`), and from the cloud's `CurrentRegion` (default `us-east-1`) when it names none. The clients from `CreateSqsClient()` and the other `Create...Client()` methods, and the raw clients, use `CurrentRegion`.

So same-named resources in two regions are separate, ARNs and queue URLs name the region a resource was created in, and a client in one region can't see another region's resources. Deliveries that address a resource by ARN go to the region the ARN names: an SNS topic can deliver to a queue in another region, and an EventBridge rule can forward to an event bus in another region.

To create a client in another region, pass the region (a `RegionEndpoint`'s `SystemName`):

```csharp
var aws = new InMemoryAwsCloud();
using var sqs = aws.CreateSqsClient("eu-west-1");

var queueUrl = (await sqs.CreateQueueAsync("orders")).QueueUrl; // https://sqs.eu-west-1.amazonaws.com/000000000000/orders
```

The region must look like one (lowercase letters and digits in hyphen-separated parts, such as `eu-west-1`), or the method throws `ArgumentException`: the cloud would otherwise not recognise it and serve the client from `CurrentRegion`. `null` means `CurrentRegion`. The second parameter, `configure`, changes the rest of the client's config once it points at the cloud, for settings such as `Timeout` or `MaxErrorRetry` (0 by default); leave its endpoint and region alone. Outside `us-east-1`, S3 wants a new bucket's region as its location constraint, as on AWS; the SDK sends the client's region for you.

If your application's SDK clients are configured for a region other than `us-east-1` and you wire them to the cloud (for example with `CreateAwsSdkHttpClientFactory`), so they are served that region's resources, create your test's own clients in the same region, or set `CurrentRegion` to match, so they see the same resources:

```csharp
var aws = new InMemoryAwsCloud { CurrentRegion = "eu-west-1" };
```

An application's client factory that takes a region can honour it with the same methods:

```csharp
public IAmazonSQS GetSqsClient(RegionEndpoint region) => cloud.CreateSqsClient(region.SystemName);
```

> Up to v1.0.x, `InMemoryAwsBus` served every request from `CurrentRegion`, whatever region its client was configured for. If your tests relied on that, set `CurrentRegion` to your application's region as above.

### SQS callers, queue policies and SSE-KMS

SDK clients are answered according to how they sign their requests, as described here for a cloud that doesn't [enforce IAM](#enforcing-iam):

- **`SenderId`.** A request signed with an access key is stamped with the cloud's `CurrentUserId` (default `AIDAIOSFODNN7EXAMPLE`), as SQS stamps the sender's IAM user id (with credentials the cloud issued, it is their user's or session's own id). An access key that is a 12-digit account id signs as that account's root user, whose id is the account id. Unsigned requests, which is what `CreateSqsClient()` sends, keep the account id.
- **Queue policies.** Explicit `Deny` statements in a queue's `Policy` are enforced for SDK clients and refused with `AccessDenied`, as SQS does. `Allow` statements are not evaluated unless the cloud enforces IAM, so a queue with no policy, or one that only allows, behaves as before. A statement whose condition uses an operator the library does not evaluate is skipped. As on SQS, a bare account-id principal reads back as `arn:aws:iam::<account>:root`, and setting `Policy` to `""` removes it. A policy over SQS's limits is refused, and so is one naming an action SQS doesn't have or a partial wildcard such as `sqs:Send*` (`sqs:*` is fine).
- **SSE-KMS.** By default every KMS key is taken to exist. Set `KmsKeyAliases` on the cloud to check aliases as SQS does: a key id, a key ARN or an AWS-managed alias (`alias/aws/sqs`) still sends normally, but any other alias must be listed, or `SendMessage` fails with `KMS.NotFoundException`. An unsigned request that the queue's policy only admits through a `"Principal": "*"` grant is anonymous, and is refused on an SSE-KMS queue.

- **Encryption attributes.** As on SQS, a queue is encrypted with a KMS key or with SQS's own, never both: setting `KmsMasterKeyId` turns `SqsManagedSseEnabled` off and the other way round, and asking for both is refused. Setting `KmsMasterKeyId` to `""` removes it and `KmsDataKeyReusePeriodSeconds`, and leaves `SqsManagedSseEnabled` at `false`.

### Account ids in ARNs and queue URLs

A cloud is one account, `CurrentAccountId` (default `000000000000`), and a request must name its resources in that account. As on AWS, an SNS request with an ARN of another account is refused with `InvalidClientTokenId`, and an SQS request with a queue URL of another account with `InvalidAddress`. The host of a queue URL doesn't matter, and neither does the account when you pass a bare queue name. The [standalone server](#standalone-server) has several accounts, and lets one publish and subscribe to another's topic.

> Up to v2.1, the account id was ignored, so such a request reached the resource of that name in the cloud's own account. If your tests hard-code ARNs or queue URLs, set `CurrentAccountId` to the account id they use.

### SNS filter policies

Subscriptions honour [filter policies](https://docs.aws.amazon.com/sns/latest/dg/sns-subscription-filter-policies.html) on either the message attributes (the default) or, with `FilterPolicyScope` set to `MessageBody`, the JSON message body. The full grammar is supported: exact matches, `anything-but`, `prefix`, `suffix`, `equals-ignore-case`, `wildcard`, `cidr`, `numeric` ranges, `exists`, `$or`, and nested keys for body-scoped policies. Invalid policies are rejected with `InvalidParameterException`, as on AWS.

```csharp
await sns.SubscribeAsync(new SubscribeRequest(topicArn, "sqs", queueArn)
{
    Attributes = new()
    {
        ["RawMessageDelivery"] = "true",
        ["FilterPolicyScope"] = "MessageBody",
        ["FilterPolicy"] = """{"order": {"status": ["shipped"], "total": [{"numeric": [">", 100]}]}}"""
    }
});

await sns.PublishAsync(topicArn, """{"order": {"status": "shipped", "total": 250}}"""); // delivered
await sns.PublishAsync(topicArn, """{"order": {"status": "placed",  "total": 250}}"""); // filtered out
```

### SNS HTTP/HTTPS subscriptions

Topics can fan out to `http` and `https` endpoints. InMemoryAws POSTs the same thing real SNS does: the `x-amz-sns-message-type`, `x-amz-sns-message-id`, `x-amz-sns-topic-arn` and `x-amz-sns-subscription-arn` headers, and either the JSON `Notification` envelope or, with `RawMessageDelivery`, the bare message plus an `x-amz-sns-rawdelivery: true` header.

The confirmation handshake works as it does on AWS. Subscribing POSTs a `SubscriptionConfirmation` message to the endpoint and the subscription stays pending (and receives nothing) until it's confirmed, either by the endpoint visiting the `SubscribeURL` in that message or by calling `ConfirmSubscription` with the `Token`. `Subscribe` returns `"pending confirmation"` instead of an ARN unless you set `ReturnSubscriptionArn`. In a test that fakes the endpoint, grab the token from the captured request and confirm it yourself; against the [standalone server](#standalone-server) the `SubscribeURL` points back at the server, so an endpoint that follows it will confirm itself.

Delivery happens in the background. Endpoints that return `5xx` or `429`, or can't be reached, are retried according to the subscription's `DeliveryPolicy`, falling back to the topic's `DeliveryPolicy` attribute (in its `{"http": {"defaultHealthyRetryPolicy": ...}}` shape, with `disableSubscriptionOverrides` honoured), and finally to the AWS defaults of three retries twenty seconds apart. Any other error is a permanent failure. The delays use the cloud's `TimeProvider`, so in tests you can advance a `FakeTimeProvider` instead of waiting.

Set `InMemoryAwsCloud.HttpClient` to control where those requests go, for example an ASP.NET Core `TestServer` client or a fake `HttpMessageHandler`:

```csharp
var aws = new InMemoryAwsCloud { HttpClient = webApplicationFactory.CreateClient() };
using var sns = aws.CreateSnsClient();

await sns.SubscribeAsync(new SubscribeRequest(topicArn, "https", "https://localhost/webhooks/orders")
{
    Attributes = new()
    {
        ["DeliveryPolicy"] = """{"healthyRetryPolicy": {"numRetries": 5, "minDelayTarget": 1, "maxDelayTarget": 30, "backoffFunction": "exponential"}}"""
    }
});

// The endpoint has now been sent a SubscriptionConfirmation. If it doesn't follow the
// SubscribeURL itself, confirm on its behalf with the token from that message:
await sns.ConfirmSubscriptionAsync(topicArn, token);
```

### SNS subscription dead-letter queues

Attach a `RedrivePolicy` to a subscription and anything that can't be delivered lands in that SQS queue: HTTP/S endpoints that exhaust their retries or return a client error, and SQS subscriptions whose queue has since been deleted. The dead-lettered message is exactly what the endpoint would have received (the SNS envelope, or the raw body for raw subscriptions).

```csharp
await sns.SubscribeAsync(new SubscribeRequest(topicArn, "https", "https://localhost/webhooks/orders")
{
    Attributes = new()
    {
        ["RedrivePolicy"] = $$"""{"deadLetterTargetArn": "{{dlqArn}}"}"""
    }
});
```

### EventBridge

InMemoryAws also emulates EventBridge, which is enough to test code built on [AWS.Messaging](https://github.com/awslabs/aws-dotnet-messaging) or anything else that publishes events and consumes them from SQS. Rules match on the full [event pattern grammar](https://docs.aws.amazon.com/eventbridge/latest/userguide/eb-event-patterns.html); matched events are delivered to SQS queues, SNS topics and other event buses (other target types are accepted but skipped), with support for `Input`, `InputPath` and `InputTransformer`. A delivery that fails goes to the target's dead-letter queue, rules with a `ScheduleExpression` fire on the cloud's `TimeProvider`, and archives record events that a replay can deliver again.

```csharp
using Amazon.EventBridge.Model;

var aws = new InMemoryAwsCloud();
using var events = aws.CreateEventBridgeClient();
using var sqs = aws.CreateSqsClient();

var queueUrl = (await sqs.CreateQueueAsync("order-events")).QueueUrl;
var queueArn = (await sqs.GetQueueAttributesAsync(queueUrl, ["QueueArn"])).Attributes["QueueArn"];

await events.PutRuleAsync(new PutRuleRequest
{
    Name = "orders-placed",
    EventPattern = """{"source": ["my.orders"], "detail-type": ["OrderPlaced"]}"""
});
await events.PutTargetsAsync(new PutTargetsRequest
{
    Rule = "orders-placed",
    Targets = [new Target { Id = "queue", Arn = queueArn }]
});

await events.PutEventsAsync(new PutEventsRequest
{
    Entries = [new PutEventsRequestEntry
    {
        Source = "my.orders",
        DetailType = "OrderPlaced",
        Detail = """{"orderId": 42}"""
    }]
});

var message = (await sqs.ReceiveMessageAsync(queueUrl)).Messages.Single();
Console.WriteLine(message.Body); // the EventBridge envelope: {"version":"0","id":...,"detail":{"orderId":42}}
```

### DynamoDB

`aws.CreateDynamoDbClient()` gives a real `AmazonDynamoDBClient`, so the SDK's higher-level APIs work on top of it too: `DynamoDBContext` (the object persistence model, including versioned saves and batch and transactional writes) and the Document Model (`Table`, `Document`).

```csharp
using Amazon.DynamoDBv2.DataModel;

var aws = new InMemoryAwsCloud();
using var dynamoDb = aws.CreateDynamoDbClient();
await dynamoDb.CreateTableAsync(new CreateTableRequest
{
    TableName = "Orders",
    KeySchema = [new KeySchemaElement("CustomerId", KeyType.HASH), new KeySchemaElement("OrderNumber", KeyType.RANGE)],
    AttributeDefinitions = [new AttributeDefinition("CustomerId", ScalarAttributeType.S), new AttributeDefinition("OrderNumber", ScalarAttributeType.N)],
    BillingMode = BillingMode.PAY_PER_REQUEST,
});

using var context = new DynamoDBContextBuilder().WithDynamoDBClient(() => dynamoDb).Build();
await context.SaveAsync(new Order { CustomerId = "c1", OrderNumber = 1 });
var orders = await context.QueryAsync<Order>("c1").GetRemainingAsync();
```

With AWS SDK v3, the Document Model under `DynamoDBContext` caches each table's description under the client's access key and endpoint, for the whole process. `CreateDynamoDbClient()` gives each client an access key of its own (it still signs nothing). If you build a DynamoDB client by hand, give it a unique access key too: with a shared key such as `test`, a client of a new cloud is handed the description of a table of the same name in an earlier cloud.

Requests are validated and answered as DynamoDB does, with its error codes and messages: numbers keep their 38 digits of precision, keys order by UTF-8 bytes, `Limit` applies before a filter, pages stop at 1 MB, and a failed transaction reports a `CancellationReasons` entry per item. Global tables (version 2019.11.21) are emulated across the cloud's regions: UpdateTable's `ReplicaUpdates` creates or deletes a replica, a same-named table in another region, and every write reaches every replica at once. Global secondary indexes may be keyed on several attributes (up to four HASH and four RANGE attributes), queried with equality on every HASH attribute and on a prefix of the RANGE attributes. Tables are `ACTIVE` as soon as `CreateTable` returns, and every other change is done when its request returns; set `DynamoDbTransitionDelay` on the cloud to have tables stay `CREATING`, `UPDATING` (a throughput change, an index build) and `DELETING`, and new or deleted global secondary indexes `CREATING` and `DELETING`, for a while on its `TimeProvider`, refusing meanwhile what DynamoDB refuses. Time to live deletes expired items on the cloud's `TimeProvider` too, every `DynamoDbTimeToLiveSweepInterval` (one second by default), so a test with a `FakeTimeProvider` decides when items expire. Provisioned throughput is recorded and reported but not enforced: requests are never throttled.

Vector indexes (`VectorIndexes` on CreateTable, `VectorIndexUpdates` on UpdateTable) and `SearchVectors` are emulated, through the low-level client, `DynamoDBContext.SearchVectorsAsync` and the Document Model's `Table.SearchVectors`. Writes are checked against each index's dimensions, and a search scores every vector in the index (an exact search, where DynamoDB's is approximate) with the index's distance function in 32-bit float arithmetic, filtered by its `SearchConditionExpression` before the `TopK` are taken. A vector index added by UpdateTable is `ACTIVE` at once; set `DynamoDbVectorIndexCreationDelay` on the cloud to have it stay `CREATING` (allocating, then backfilling) for a while on its `TimeProvider`, as on AWS, where it can't be searched.

DynamoDB Streams is served too, through `aws.CreateDynamoDbStreamsClient()`. In AWS SDK v4 its client is a separate package, `AWSSDK.DynamoDBStreams`, which your project needs to reference for the method to appear.

### S3

`aws.CreateS3Client()` gives a real `AmazonS3Client`, addressing buckets path-style; clients you configure yourself may use virtual-hosted-style addresses (`bucket.s3.region.amazonaws.com`) too, and both reach the same buckets.

```csharp
using Amazon.S3.Model;

var aws = new InMemoryAwsCloud();
using var s3 = aws.CreateS3Client();
await s3.PutBucketAsync("invoices");
await s3.PutObjectAsync(new PutObjectRequest { BucketName = "invoices", Key = "2024/001.json", ContentBody = "{}" });

var listed = await s3.ListObjectsV2Async(new ListObjectsV2Request { BucketName = "invoices", Prefix = "2024/" });
```

Requests are validated and answered as S3 does, with its error codes and messages, over its REST-XML protocol: the SDK's streamed uploads (`aws-chunked`, with trailing checksums) are decoded and their checksums checked, ETags are MD5s (of the parts' MD5s for a multipart object), keys list in UTF-8 byte order, and an object written without a checksum gets S3's CRC64NVME. Bucket names are global, as on AWS, but each bucket lives in the region it was created in: outside `us-east-1`, CreateBucket needs that region as its `LocationConstraint`, and a request signed for another region is refused with the bucket's region in `x-amz-bucket-region`. New buckets block SSE-C uploads, as S3 does since April 2026, until PutBucketEncryption allows them.

Event notifications are delivered during the request that causes them: to SQS queues and SNS topics (whose policies must admit `s3.amazonaws.com`, as PutBucketNotificationConfiguration checks), and with `EventBridgeConfiguration` to the default event bus. Time-based behaviour runs on the cloud's `TimeProvider`: Object Lock retention, restores of archived objects, presigned URL expiry, CreateSession credentials, and lifecycle expiry dates in `x-amz-expiration`. Lifecycle rules, replication and inventory are validated and stored, and replication copies each write at once, but nothing transitions or expires objects in the background.

Signatures aren't checked by default. To have S3 authenticate requests (SigV4 headers and presigned URLs, chunk signatures, a 15-minute clock-skew window, and the SigV2 signatures boto3 presigns with by default), give the cloud the secret of each access key whose requests it should check:

```csharp
var aws = new InMemoryAwsCloud
{
    SecretAccessKeys = new Dictionary<string, string> { ["AKIDEXAMPLE"] = "secret" },
};
```

Requests signed with any other access key, and unsigned ones, are served as before, unless the cloud [enforces IAM](#enforcing-iam) strictly, which refuses keys it doesn't know.

### IAM and STS

`cloud.CreateIamClient()` and `cloud.CreateStsClient()` give real `AmazonIdentityManagementServiceClient` and `AmazonSecurityTokenServiceClient` instances. IAM is global, as on AWS: every region sees the same users, roles and policies.

```csharp
using Amazon.IdentityManagement.Model;
using Amazon.Runtime;
using Amazon.SecurityToken.Model;

var cloud = new InMemoryAwsCloud { IamEnforcement = IamEnforcement.Strict }; // by default, refusals are only recorded
using var root = cloud.CreateIamClient();
await root.CreateUserAsync(new CreateUserRequest("alice"));
await root.AttachUserPolicyAsync(new AttachUserPolicyRequest { UserName = "alice", PolicyArn = "arn:aws:iam::aws:policy/IAMReadOnlyAccess" });
var key = (await root.CreateAccessKeyAsync(new CreateAccessKeyRequest { UserName = "alice" })).AccessKey;

// Pass credentials to act as whoever they belong to.
using var alice = cloud.CreateIamClient(new BasicAWSCredentials(key.AccessKeyId, key.SecretAccessKey));
await alice.ListUsersAsync();                              // allowed by the policy
await alice.CreateUserAsync(new CreateUserRequest("bob")); // throws: AccessDenied
```

Who a request acts as depends on what it is signed with:

| Signed with | Acts as |
| --- | --- |
| Nothing (a `Create...Client()` given no credentials), the account's id, or a key in `SecretAccessKeys` | The account's root user, who may do anything |
| An access key from `CreateAccessKey` | That user |
| Credentials from `AssumeRole`, `GetSessionToken` or `GetFederationToken` | That session, until it expires |
| Any other access key (`test`, say) | The root user, unless enforcement is `Strict`, which refuses it |

#### Enforcing IAM

The cloud's `IamEnforcement` says what happens to a request that IAM would refuse. By default (`Audit`) it is served and recorded, so adding a user or role to a cloud never breaks code that has no policies. `Strict` refuses it, as AWS does.

| | `Audit` | `Strict` |
| --- | --- | --- |
| What a user or session may do | Anything; what its policies don't allow is recorded | What its policies, and the resource's, allow |
| Access keys the cloud doesn't know | The root user, recorded | Refused |
| SNS, EventBridge or S3 delivering to a queue or topic | Delivered, recorded if the policy doesn't allow it | Delivered only if the policy allows it |
| Principals that a policy names, and roles that a service is given | Recorded if missing or not assumable | Must exist, and trust the service |

At both levels, an explicit `Deny` in the policy of a queue, topic, event bus, table or bucket is enforced, and credentials the cloud issued must be right: a wrong signature, a deleted key or an expired session is refused.

`Strict` is the level to test permissions with. A queue subscribed to a topic then needs a policy that lets `sns.amazonaws.com` send to it, as on AWS.

To see what `Strict` would refuse before you turn it on, look in `cloud.IamAudit`:

```csharp
var cloud = new InMemoryAwsCloud();

// ... run your application ...

foreach (var entry in cloud.IamAudit.Entries)
{
    Console.WriteLine($"{entry.Count}x {entry}");
    // 3x arn:aws:iam::000000000000:user/alice is not authorized to perform: sqs:SendMessage on resource: ...
}
```

The same refusal is one entry with a `Count`, and `Strict` records what it refuses there too. The audit holds the first 1,000 different refusals, and `DroppedCount` counts the rest. Under `Audit` a request can get further than it would under `Strict`, and be recorded for something it would never have reached.

#### What is evaluated

- Every operation of every service is covered, except the IAM and STS operations the cloud doesn't implement. Each `Create...Client()` takes credentials as `CreateIamClient` does, so you can test that your code works with the permissions its role has:

  ```csharp
  using Amazon.SecurityToken.Model;

  using var sts = cloud.CreateStsClient();
  var session = await sts.AssumeRoleAsync(new AssumeRoleRequest { RoleArn = roleArn, RoleSessionName = "test" });
  using var sqs = cloud.CreateSqsClient(session.Credentials); // may do what the role may
  ```
- The policies on queues, topics, event buses, tables and buckets are evaluated together with the caller's own: they can allow what those don't, and a `Deny` in either wins. In its own account, the root user is refused only by a resource policy's explicit `Deny`.
- Identity policies, group policies, permissions boundaries, session policies, trust policies, conditions and policy variables are evaluated as IAM does, and a refusal names the kind of policy that caused it. The signature of a request made with credentials the cloud issued is checked.
- S3 replication copies only what its role allows, and PutRule refuses a role EventBridge can't assume.
- Changes take effect at once, where AWS takes a few seconds. Credentials expire on the cloud's `TimeProvider`.
- AWS's own policies (`arn:aws:iam::aws:policy/...`) are a copy of the common ones. One that is missing is `NoSuchEntity`. About a quarter come without their document: a request that only such a policy could allow is not refused.
- A role can be assumed only in its own account.

#### Recording every request

The audit holds only refusals. To record every request to every service, with who made it, how it ended and which IAM permissions it took, turn on usage tracking. It can also write the policy that your code needs:

```csharp
var cloud = new InMemoryAwsCloud { UsageTrackingEnabled = true };

// ... run your application ...

foreach (var operation in cloud.UsageTracker.Operations)
{
    Console.WriteLine($"{operation.Principal} {operation.Service}:{operation.Action} {operation.ErrorCode ?? "OK"} {operation.Authorization}");
    // arn:aws:iam::000000000000:user/alice sqs:SendMessageBatch OK WouldBeRefused
}

Console.WriteLine(cloud.UsageTracker.GenerateIamPolicyJson()); // allows sqs:SendMessage on the queue, ...
```

The policy covers what was asked for, whether or not it was allowed or succeeded, so set up your resources before you turn tracking on, or call `cloud.UsageTracker.Clear()` after. It names S3 objects by bucket (`arn:aws:s3:::my-bucket/*`), and has no conditions.

Tracking is off by default because it keeps every operation. In a cloud that runs for long, set `cloud.UsageTracker.MaxOperations` to keep only the latest; the policy then covers only those.

### Integrating with an existing `HttpClientFactory`

When integration-testing an application that registers its own `Amazon.Runtime.HttpClientFactory`
in DI (for example, one that delegates to `IHttpClientFactory` for all AWS SDK clients), use
`InMemoryAwsSdkHttpClientFactory` (an `Amazon.Runtime.HttpClientFactory`, not .NET's `IHttpClientFactory`)
to intercept only the services backed by the in-memory cloud and let the rest reach their real endpoints:

```csharp
using InMemoryAws;
using InMemoryAws.Http;

var aws = new InMemoryAwsCloud();

// In your test's DI setup, replace the application's HttpClientFactory.
// The fallback is a one-liner — adapt it to whatever pipeline the app uses.
services.AddSingleton<Amazon.Runtime.HttpClientFactory>(sp =>
    aws.CreateAwsSdkHttpClientFactory(cfg =>
        sp.GetRequiredService<IHttpClientFactory>().CreateClient(cfg.GetType().Name)));
```

For full control you can also construct the handler directly:

```csharp
var handler = new InMemoryAwsHttpMessageHandler(aws, AwsServiceType.Sqs);
var client = new HttpClient(handler);
```

## Standalone server

If you'd rather run something out of process, for example for a non-.NET service or to poke at queues by hand, the same cloud is available as a small HTTP server that speaks the SQS, SNS, EventBridge, DynamoDB, S3, IAM and STS wire protocols. Point any AWS SDK at it with `ServiceURL = "http://localhost:5050"` and fake credentials (for S3, also `ForcePathStyle = true`, or boto3's `addressing_style: path`).

Run it with Docker:

```bash
docker run --rm -p 5050:5050 ghcr.io/justeattakeaway/inmemory-aws
```

or grab a native binary for your platform from the [GitHub releases](https://github.com/justeattakeaway/InMemoryAws/releases) (`inmemory-aws-<rid>.tar.gz` / `.zip`), or run it from source:

```bash
dotnet run --project src/InMemoryAws.Server -- --port 5050 --region us-east-1 --account-id 000000000000
```

| Option | Default | Description |
| --- | --- | --- |
| `--port` | `5050` | Port to listen on. Queue URLs are generated with this base address. |
| `--region` | `us-east-1` | Region for requests that don't name one. A request signed for another region is served from that region's resources. |
| `--account-id` | `000000000000` | The default account. |
| `--iam-enforcement` | `audit` | What happens to a request IAM would refuse, in every account: `audit` records it, `strict` refuses it (see [Enforcing IAM](#enforcing-iam)). |

The server is multi-account: if the access key ID in a request's `Authorization` header is a 12-digit number, that account gets its own isolated cloud, created on first use. An access key or session that an account's IAM or STS issued is served from that account too. This mirrors the LocalStack convention and lets parallel test runs share one server without seeing each other's queues or tables.

Accounts reach each other through SNS topics: one can publish to another's topic, and subscribe to it. As on AWS, both accounts must allow it. The topic's policy must admit the caller or its account, which goes for an account's root user too, and a user or session also needs a policy of its own that allows `sns:Publish` or `sns:Subscribe`. By default a request they don't allow is served and recorded; with `--iam-enforcement strict` it is refused. The caller's account keeps the record, in its audit and its API calls. An ARN that names an account the server hasn't seen is refused with `InvalidClientTokenId` and doesn't create the account.

A queue of one account can receive from a topic of another, as [AWS documents](https://docs.aws.amazon.com/sns/latest/dg/sns-send-message-to-sqs-cross-account.html):

- **The queue's account subscribes it:** the topic's policy must allow `sns:Subscribe`, and the queue receives at once.
- **Any other account subscribes it:** the queue is sent a `SubscriptionConfirmation`, and receives nothing more until someone visits its `SubscribeURL` or passes its `Token` to `ConfirmSubscription`. Subscribing it again sends the message again.
- **Either way** the queue's policy must let the topic send to it.

The account that subscribes owns the subscription, and only it can read and change the subscription's attributes. When another account unsubscribes it, or someone follows an `UnsubscribeURL`, the subscription is listed as `Deleted` for 72 hours, during which subscribing again has no effect, and its endpoint is sent an `UnsubscribeConfirmation` whose token restores it. An `UnsubscribeURL` doesn't work for a queue its own account subscribed, nor for a subscription confirmed with `AuthenticateOnUnsubscribe`.

Every other operation, and deliveries other than a topic's to a queue, stay within one account.

With `--iam-enforcement strict`, sign as an account's root user with its id as the access key: any other key the server didn't issue is refused. `GET /_ui/api/iam-audit` answers what IAM refused, or with `audit` would have refused, as JSON, and `DELETE` clears it (add `?account=` for an account other than the default).

### Dashboard

The server hosts a dashboard at `http://localhost:5050/_ui` that updates live as your application runs. It shows every queue, topic and subscription for the selected account and region with a graph of how they're wired together, lets you peek at pending and in-flight messages, delete or redrive them, publish a message to a topic, and shows a feed of the latest API calls (the server keeps 1,000 an account), with who made each one, how it ended and whether IAM allows it. The **IAM audit** tab lists what IAM refused, or would refuse with `--iam-enforcement strict`.
