# AWS emulator evaluation suite (SQS, SNS, EventBridge, DynamoDB, S3, IAM and STS)

These are C# ports of the SQS, SNS, EventBridge, DynamoDB, S3, IAM and STS checks in AWS's
[emulator evaluation suite](https://github.com/aws/aws-emulator-evaluation-suite), pinned at the
commit recorded in [UPSTREAM.md](UPSTREAM.md), which lists every upstream check in the tracked
directories and what became of it here (see [Keeping up with upstream](#keeping-up-with-upstream)). Each upstream `check_<name>.py` was verified against real AWS. Each one
becomes one test file here, with the same steps, waits and assertion messages, so the two can be
compared side by side:

| Upstream | Here | Display name |
|---|---|---|
| [`behavioral/sqs/check_<name>.py`](https://github.com/aws/aws-emulator-evaluation-suite/tree/main/behavioral/sqs) | `Sqs/<Name>.cs` | `sqs.<id>` |
| [`behavioral/sns/check_<name>.py`](https://github.com/aws/aws-emulator-evaluation-suite/tree/main/behavioral/sns) | `Sns/<Name>.cs` | `sns.<id>` |
| [`behavioral/sns__sqs/check_<name>.py`](https://github.com/aws/aws-emulator-evaluation-suite/tree/main/behavioral/sns__sqs) | `SnsSqs/<Name>.cs` | `sns__sqs.<id>` |
| [`behavioral/events/check_<name>.py`](https://github.com/aws/aws-emulator-evaluation-suite/tree/main/behavioral/events) | `Events/<Name>.cs` | `events.<id>` |
| [`behavioral/events__sqs/check_<name>.py`](https://github.com/aws/aws-emulator-evaluation-suite/tree/main/behavioral/events__sqs) | `EventsSqs/<Name>.cs` | `events__sqs.<id>` |
| [`behavioral/events__sns__sqs/check_<name>.py`](https://github.com/aws/aws-emulator-evaluation-suite/tree/main/behavioral/events__sns__sqs) | `EventsSnsSqs/<Name>.cs` | `events__sns__sqs.<id>` |
| [`behavioral/dynamodb/check_<name>.py`](https://github.com/aws/aws-emulator-evaluation-suite/tree/main/behavioral/dynamodb) | `DynamoDb/<Name>.cs` | `dynamodb.<id>` |
| [`behavioral/dynamodbstreams/check_<name>.py`](https://github.com/aws/aws-emulator-evaluation-suite/tree/main/behavioral/dynamodbstreams) | `DynamoDbStreams/<Name>.cs` | `dynamodbstreams.<id>` |
| [`behavioral/dynamodb__dynamodbstreams/check_<name>.py`](https://github.com/aws/aws-emulator-evaluation-suite/tree/main/behavioral/dynamodb__dynamodbstreams) | `DynamoDbDynamoDbStreams/<Name>.cs` | `dynamodb__dynamodbstreams.<id>` |
| [`behavioral/s3/check_<name>.py`](https://github.com/aws/aws-emulator-evaluation-suite/tree/main/behavioral/s3) | `S3/<Name>.cs` | `s3.<id>` |
| [`behavioral/s3__sqs/check_<name>.py`](https://github.com/aws/aws-emulator-evaluation-suite/tree/main/behavioral/s3__sqs) | `S3Sqs/<Name>.cs` | `s3__sqs.<id>` |
| [`behavioral/s3__sns__sqs/check_<name>.py`](https://github.com/aws/aws-emulator-evaluation-suite/tree/main/behavioral/s3__sns__sqs) | `S3SnsSqs/<Name>.cs` | `s3__sns__sqs.<id>` |
| [`behavioral/events__s3__sqs/check_<name>.py`](https://github.com/aws/aws-emulator-evaluation-suite/tree/main/behavioral/events__s3__sqs) | `EventsS3Sqs/<Name>.cs` | `events__s3__sqs.<id>` |
| [`behavioral/events__s3/check_<name>.py`](https://github.com/aws/aws-emulator-evaluation-suite/tree/main/behavioral/events__s3) | `EventsS3/<Name>.cs` | `events__s3.<id>` |
| [`behavioral/iam/check_<name>.py`](https://github.com/aws/aws-emulator-evaluation-suite/tree/main/behavioral/iam) | `Iam/<Name>.cs` | `iam.<id>` |
| [`behavioral/sts/check_<name>.py`](https://github.com/aws/aws-emulator-evaluation-suite/tree/main/behavioral/sts) | `Sts/<Name>.cs` | `sts.<id>` |
| [`behavioral/iam__sts/check_<name>.py`](https://github.com/aws/aws-emulator-evaluation-suite/tree/main/behavioral/iam__sts) | `IamSts/<Name>.cs` | `iam__sts.<id>` |
| [`behavioral/iam__s3/check_<name>.py`](https://github.com/aws/aws-emulator-evaluation-suite/tree/main/behavioral/iam__s3) | `IamS3/<Name>.cs` | `iam__s3.<id>` |
| [`behavioral/iam__s3__sts/check_<name>.py`](https://github.com/aws/aws-emulator-evaluation-suite/tree/main/behavioral/iam__s3__sts) | `IamS3Sts/<Name>.cs` | `iam__s3__sts.<id>` |
| [`behavioral/iam__sqs__sts/check_<name>.py`](https://github.com/aws/aws-emulator-evaluation-suite/tree/main/behavioral/iam__sqs__sts) | `IamSqsSts/<Name>.cs` | `iam__sqs__sts.<id>` |
| [`behavioral/iam__sns/check_<name>.py`](https://github.com/aws/aws-emulator-evaluation-suite/tree/main/behavioral/iam__sns) | `IamSns/<Name>.cs` | `iam__sns.<id>` |
| [`behavioral/dynamodb__iam__sts/check_<name>.py`](https://github.com/aws/aws-emulator-evaluation-suite/tree/main/behavioral/dynamodb__iam__sts) | `DynamoDbIamSts/<Name>.cs` | `dynamodb__iam__sts.<id>` |
| [`behavioral/dynamodb__dynamodbstreams__iam__sts/check_<name>.py`](https://github.com/aws/aws-emulator-evaluation-suite/tree/main/behavioral/dynamodb__dynamodbstreams__iam__sts) | `DynamoDbDynamoDbStreamsIamSts/<Name>.cs` | `dynamodb__dynamodbstreams__iam__sts.<id>` |
| [`behavioral/events__iam__sqs__sts/check_<name>.py`](https://github.com/aws/aws-emulator-evaluation-suite/tree/main/behavioral/events__iam__sqs__sts) | `EventsIamSqsSts/<Name>.cs` | `events__iam__sqs__sts.<id>` |
| [`behavioral/events__iam__sns__sqs__sts/check_<name>.py`](https://github.com/aws/aws-emulator-evaluation-suite/tree/main/behavioral/events__iam__sns__sqs__sts) | `EventsIamSnsSqsSts/<Name>.cs` | `events__iam__sns__sqs__sts.<id>` |
| [`behavioral/events__iam__sts/check_<name>.py`](https://github.com/aws/aws-emulator-evaluation-suite/tree/main/behavioral/events__iam__sts) | `EventsIamSts/<Name>.cs` | `events__iam__sts.<id>` |
| [`behavioral/events__sts/check_<name>.py`](https://github.com/aws/aws-emulator-evaluation-suite/tree/main/behavioral/events__sts) | `EventsSts/<Name>.cs` | `events__sts.<id>` |

- **Same verdicts:** each test gets the same verdict the Python check got when it was run with boto3
  against `InMemoryAws.Server`. Of the 313 checks added in v1.0.5, 15 can't be graded there and pass
  only here: they need HTTPS (seven, six of them for the `https://` in a queue URL), a website
  endpoint (three), an endpoint discovered by its AWS host name (two), or settings the server
  doesn't have (`DynamoDbTransitionDelay` for two, `SecretAccessKeys` for one).
- **Real AWS clients:** tests use real `AmazonSQSClient`s, `AmazonSimpleNotificationServiceClient`s,
  `AmazonEventBridgeClient`s, `AmazonDynamoDBClient`s, `AmazonDynamoDBStreamsClient`s,
  `AmazonS3Client`s, `AmazonIdentityManagementServiceClient`s and `AmazonSecurityTokenServiceClient`s over the in-memory HTTP handler, through `FidelityContext`, the C# version of the Python `ctx`.
- **Exactly the check's requests:** the test run's SDK tracing adds trace context to every request
  (a `traceparent` message attribute on Publish, an `AWSTraceHeader` on SendMessage), which boto3
  doesn't, so `FidelityContext` turns that off for the whole check.
- **Isolation:** every test gets its own `InMemoryAwsCloud`, on its own virtual clock. The cloud turns on
  the library's strict KMS mode, `KmsKeyAliases`, so it refuses unknown KMS aliases, as AWS does.
  Regions need no setting: the library always serves each region's resources separately.
- **Left out:** checks that also need KMS, CloudFormation, CloudWatch or Lambda are not ported, nor SNS checks about Lambda, Firehose or HTTP/S endpoints built from
  them, nor EventBridge checks
  about targets and features the library doesn't emulate (see below). A check that only reads the
  account id from `sts:GetCallerIdentity` is ported, with `ctx.Account` (and `ctx.CallerArn`, the
  account's root user) in its place.

## Keeping up with upstream

[UPSTREAM.md](UPSTREAM.md) is a snapshot of every check in the tracked upstream directories at a
pinned upstream commit: the last commit to change each check, and whether it is ported (and where),
a known gap, or not ported (and why). `tools/SyncEvaluationSuite` writes it from upstream and the
ports; only the reasons are written by hand.

Each port records the upstream commit it was translated at, in its header:

```csharp
// Translated from behavioral/sqs/check_<name>.py
// (https://github.com/aws/aws-emulator-evaluation-suite, commit 4df2823).
```

A port is current while upstream's file at the pinned commit is the same as at that commit, and
**stale** once upstream changes it.

```bash
# Is there drift upstream? (writes nothing; exits 1 if there is)
dotnet run --project tools/SyncEvaluationSuite -- --ref main --check

# Move the pin to upstream main: rewrites UPSTREAM.md and writes the work list
dotnet run --project tools/SyncEvaluationSuite -- --ref main

# Refresh UPSTREAM.md after changing ports or reasons (the pin stays)
dotnet run --project tools/SyncEvaluationSuite
```

The tool keeps a blob-less clone of upstream in `artifacts/evaluation-suite/upstream.git`, and
writes the work list to `artifacts/evaluation-suite/drift.md`: each new, stale, changed or removed
check, with the upstream diff, a local copy of its source and a suggested file for its port. To
update the suite, move the pin, then work through the list:

- **new:** port it (the header names the pinned commit), or write a reason into its row.
- **stale:** apply the diff to the port, and set the commit in its header to the pin.
- **review:** a check that isn't ported changed upstream. Check that its reason still holds, then
  set its status back to `not ported`.
- **removed upstream:** delete the port, or move it when the list says a new check is its rename.
- **new upstream directories:** add a `## behavioral/<directory>` heading to UPSTREAM.md to track
  one.

Run the new and changed tests, mark the ones that don't pass with `KnownFidelityGap`, run the tool
again until it reports nothing to do, and update the counts in this README and in `CLAUDE.md` from
UPSTREAM.md's summary. The build runs the tool with `--check`, so UPSTREAM.md always matches the
ports, and a weekly workflow (`evaluation-suite-drift`) runs `--ref main --check` to report drift.

## SQS scope

The SQS ports cover SQS without the services around it: 504 of the 527 checks in `behavioral/sqs`.
494 pass and 10 are known gaps: seven refusals SQS times (`FidelityGap.Validation`: a second
PurgeQueue within 60 seconds, even of an empty queue, and CreateQueue of a name deleted moments before), GetQueueAttributes
with no attribute names (`FidelityGap.Other`), which answers every attribute for compatibility,
a queue policy conditioned on the caller's organization (`FidelityGap.Other`; the cloud's account is in
none), and a queue policy that denies requests from outside a VPC endpoint (`FidelityGap.SourceVpce`): the
library doesn't model `aws:SourceVpce`, so it skips the statement and local clients aren't locked out.

These 23 checks are not ported, because they need another service ([UPSTREAM.md](UPSTREAM.md)
gives each one's reason):

- **CloudFormation stacks** (10).
- **KMS keys** (11): customer-managed keys for SSE-KMS, and the AWS-managed `alias/aws/sqs` key.
- **CloudWatch alarms** (1).
- **Lambda functions, with IAM roles** (1).

## SNS scope

The SNS ports cover SNS as a message bus for SQS: standard and FIFO topics, SQS subscriptions,
Publish and PublishBatch, message attributes, filter policies, raw delivery, the delivered envelope
and its signature, FIFO ordering and deduplication, subscription dead-letter queues, deliveries to
deleted or misconfigured queues, topic and subscription attributes, tags, permissions and topic
policies, validation, email subscriptions (which stay pending confirmation), and the bookkeeping
of mobile push (platform applications and endpoints) and SMS (attributes, opt-outs, the sandbox):
436 of the 469 checks in `behavioral/sns` and `behavioral/sns__sqs`. 431 pass and 5 are known
gaps, the first three kept deliberately:

- **Push credentials** (1, `FidelityGap.Other`): platform credentials are never checked against a
  push service, so tests can use fake ones.
- **No grant for SNS** (2, `FidelityGap.SnsUngrantedQueues`): a queue with no policy still receives
  SNS's deliveries, kept deliberately because most test setups add no policy, so the checks that
  expect such a delivery refused (and dead-lettered) don't pass. A policy that denies SNS, or admits
  it only for other topics, is enforced.
- **The runner's budget** (2, `FidelityGap.EmulatorBudget`): each receives until `time_left() - 60`
  seconds, a deadline already past under the runner's 60-second budget, so it gives up before its
  first receive, whatever the emulator:
  `sns__sqs.content-based-deduplication-on-a-standard-topic-rejected-and-its-identical-bodies-both-delivered` and
  `sns__sqs.content-deduplicating-fifo-queue-keeps-identical-bodies-its-fifo-topic-sent-under-distinct-ids`.

These 33 checks are not ported, because they need another service
([UPSTREAM.md](UPSTREAM.md) gives each one's reason):

- **HTTP/S or Lambda endpoints, which these checks build from Lambda functions and IAM roles** (13).
- **Firehose subscriptions (Firehose, S3, IAM)** (4).
- **CloudFormation stacks** (9).
- **CloudWatch Logs delivery-status logging (IAM, Logs)** (4).
- **KMS keys** (3).


## EventBridge scope

The EventBridge ports cover EventBridge as a message router in front of SQS and SNS: event buses,
rules, event patterns and TestEventPattern, PutEvents and its validation and partial failures,
targets to SQS (standard and FIFO), SNS and other event buses, Input, InputPath and
InputTransformer, target dead-letter queues and retry policies, bus resource policies, tags,
archives and replays, scheduled rules, listing and pagination, partner event sources, global
endpoints, connections and API destinations, and error codes: 444 of the 511 checks in
`behavioral/events`, `behavioral/events__sqs`, `behavioral/events__sns__sqs`, the `events__iam__*`
directories and the `eventbridgev2*` directories. 433 pass and 11 are known gaps.

Partner event sources are ported (12 checks): only a registered SaaS partner can create one, and
the cloud's account never is one, so every partner-side operation is refused for the source's
namespace, as AWS refuses it, and the customer side (Activate, Deactivate, DescribeEventSource)
never finds a source.

Global endpoints are ported (12 checks): their lifecycle, and PutEvents with `EndpointId`
delivering to the primary bus and, with replication enabled, to the secondary. Route 53 and
CloudWatch are not emulated, and these checks use them only as setup: they create a Route 53
health check (one backs it with a CloudWatch alarm it leaves at OK) only to put its ARN on the
endpoint. The ports use `FidelityContext.HealthCheckArn()`, a well-formed health check ARN the cloud
stores and echoes but never evaluates, so an endpoint is always healthy and never fails over.

Connections and API destinations are ported (22 checks): connection authorization (API key, basic
and OAuth client credentials, whose token request goes to the endpoint), redaction, and delivery to
HTTP endpoints with retries, dead letters and rate limits on the cloud's clock. The Python checks call
an HTTP endpoint they build as a Lambda function URL (Lambda, IAM), whose function records each
request it admits in an SQS capture queue. The ports serve the same handler (`CaptureFunction`) through
`FidelityHttpEndpoints`, which is the cloud's `HttpClient` in every check and reaches nothing else: a
`.invalid` host does not resolve, and a documentation address such as `192.0.2.1` never answers.

Archives and replays are ported (31 checks): they are self-contained, need nothing outside the cloud,
and run on the cloud's clock like everything else.

The checks that touch IAM:

- **IAM only as setup** (9 checks): a check that creates a role only to put its ARN on a rule or
  target, and really asserts what EventBridge does with it, is ported. The port uses
  `ctx.RoleArn(name)`, a well-formed role ARN the cloud stores and echoes but never assumes; the
  Python run's front proxy answers the IAM calls with a stub. Two of these also call
  `ec2:DescribeRegions` to pick a second region: the port uses `us-east-1`, as that call answers for
  `us-west-2`.
- **Resource policies** (queue and topic policies naming `events.amazonaws.com`, bus policies from
  PutPermission): ported. What the library enforces is described with each gap.
- **IAM enforcement** (11 checks): a check that assumes a role and grades what the role's own
  policies allow (a missing `iam:PassRole`, an identity-policy condition, a role denied by an
  explicit Deny), or that PutRule refuses a role `events.amazonaws.com` can't assume, is ported and
  creates its roles in the cloud's IAM.

These 67 checks are not ported ([UPSTREAM.md](UPSTREAM.md) gives each one's reason):

- **EventBridge v2** (`eventbridgev2`, `eventbridgev2__iam__sqs`, `eventbridgev2__iam__sns__sqs`): a newer, separate API with buses addressed by ARN, subscribers, event sources, JSONata transformers and `PutRawEvents`, not the `events` API this library emulates (46).
- **Lambda targets** (4).
- **Step Functions targets** (4).
- **Kinesis targets** (1).
- **CloudWatch Logs targets** (1).
- **KMS keys** (customer-managed keys on buses, queues and topics) (6).
- **CloudFormation stacks** (5).

Eleven EventBridge ports stay known gaps (and two more in `events__s3__sqs`, see [S3 scope](#s3-scope)):

- **No grant for EventBridge** (4, `FidelityGap.EventBridgeUngrantedTargets`): a queue or topic
  whose policy says nothing about EventBridge still receives its deliveries, as SNS deliveries do,
  because most test setups add no policy. A policy that denies EventBridge, or admits it only for
  other rules, is enforced. Real AWS answers a queue with no policy as `NO_PERMISSIONS` in one check
  and as `NO_RESOURCE` in another.
- **The runner's budget** (7, `FidelityGap.EmulatorBudget`): each fails against any emulator under
  the runner's 60-second budget, and passes here with a longer one.
  `events__sqs.events-archive-replay-rule-matching-replay-name-exists-false-is-not-redelivered`
  spends the budget in its own settle loops and drains before it reaches the archive;
  `events__sqs.deleted-rule-stops-delivering-while-a-sibling-rule-on-the-same-pattern-keeps-delivering`
  needs a 40-second quiet window and gives it `max(time_left() - 60, time_left() / 2)`; and five
  `events` pattern checks (`anything-but-excludes-only-values-of-its-operand-type`,
  `exists-matches-on-the-resources-field-inside-or-and-beside-a-value-alternative`,
  `exists-verdicts-are-complementary-across-scalar-and-array-element-types`,
  `suffix-matches-any-array-element-any-listed-operand-and-the-whole-value` and
  `suffix-never-matches-non-string-values-or-near-miss-strings`) poll until
  `min(240, time_left() - 60)`, a deadline already past before their first receive.

One port passes although its Python check failed against the server:
`events__sqs.custom-bus-fanout-is-at-least-once-and-order-independent`. Its own waits add up to
about 57 seconds, and the server's real request latency pushed it past the runner's 60-second budget.
On virtual time it finishes inside the budget, and every assertion holds.

## DynamoDB scope

The DynamoDB ports cover the whole of DynamoDB that needs no other service: tables and indexes,
item reads and writes, condition, update, projection and filter expressions and the legacy
parameters, Query and Scan, batches and transactions, PartiQL, consumed capacity, size and
validation limits, tags, resource policies, backups and point-in-time restore, time to live,
vector indexes and `SearchVectors`, global tables (replicas in other regions), DynamoDB Streams, the JSON wire protocol (`x-amz-crc32`, `__type`) and concurrency: 1846 of the 1958
checks in `behavioral/dynamodb`, `behavioral/dynamodbstreams` and `behavioral/dynamodb__dynamodbstreams`. 1803 pass and 43 are known gaps.

`DynamoDbFidelity.cs` holds what the ports share:

- **Values as boto3 writes them:** `Ddb` builds attribute values and items
  (`Item(("pk", S("a")), ("n", N("1")))`), and `Py.Repr` and `Py.Equal` give Python's `repr()` and
  `==` over what boto3 would hand back, so assertion messages read as the Python's `{x!r}` does.
- **Waiters:** `WaitForTableExists` and `WaitForTableNotExists` are boto3's `table_exists` and
  `table_not_exists`, on the check's clock.
- **Raw requests:** `ctx.DynamoDbRaw(operation, json)` sends a hand-written body, for what the
  .NET SDK can't send (wrong JSON types, an attribute value with no type or two) and for checks
  that read the raw response.

The generated families that seed a table with BatchWriteItem and then grade Scan, Query or GetItem
(`ddb-frc-*`, `ddb-gsi-*`, `ddb-sfa-*`, ...) inline the same helpers in every Python file. Here
`DynamoDbSeededTables.cs` holds them once (`SeededTable`: `_make_table`, `_seed`, the paginated
`_scan` with its summed counts, `_count`, polling on the check's clock, `_ids`, `_error`), and
each family's estate, its seed and table shape, is a `DynamoDbEstate.<Family>.cs` (`FrcEstate`,
`GsiEstate`, `SfaEstate`, `SsEstate`, `WfEstate`), imported with `using static`.

The .NET SDK differs from boto3 in a few places the ports work around:

- **Requests boto3 refuses:** boto3 checks requests against the model before sending them. Checks
  that turn this off (`parameter_validation=False`) send through the ordinary client, which never
  checks. The SDK's Roslyn analyzers reject some literal constraint violations (`Limit = 0`, an
  empty table name), so those values come from fields.
- **Retries:** clients retry as the runner's do (standard mode, 3 attempts). The .NET SDK numbers
  every attempt `attempt=N; max=M` in `amz-sdk-request`, where botocore leaves `max` off the first,
  and the two retry checks assert the .NET form.
- **Refused calls:** an error throws, so a check's assertion that a refused call returned no
  `Items` stays as a comment.
- **Endpoint discovery:** the .NET SDK sends no DescribeEndpoints for DynamoDB, so
  `dynamodb.discovery-enabled-and-disabled-clients-share-items-and-refusals-on-own-table` does what
  botocore's discovery does: it describes the endpoints itself and sends the discovering client's
  table requests to the address they name. Its assertion that that client sent DescribeEndpoints
  holds by construction; the rest is graded as in Python.

The 19 checks that call STS only for the account id are ported with `ctx.Account`. These 112 checks
are not ported, because they need another service:

- **S3 (exports and imports)** (75): table exports and imports, and bulk puts from S3.
- **CloudFormation stacks** (12).
- **Kinesis streaming destinations** (10).
- **Application Auto Scaling** (6).
- **KMS keys** (5).
- **IAM roles, role assumption and Lambda** (2).
- **CloudWatch metrics** (2).

The 43 known gaps, by root cause:

| `FidelityGap` | Checks | What the library doesn't do |
|---|---|---|
| `DynamoDbAuthentication` | 5 | Signature checks: an unsigned, incompletely signed or tampered request is served |
| `DynamoDbThroughput` | 20 | Throttling: provisioned throughput and an on-demand table's ceilings (`OnDemandThroughput`) are reported, never enforced |
| `DynamoDbTransactionConflicts` | 5 | Conflicts: every request runs whole under the store's lock, so transactions never overlap and nothing is refused `TransactionConflict` or `TransactionConflictException` |
| `DynamoDbDetail` | 1 | `dynamodb.deep-dynamodb-1-ddbvec-inline-filter-range-comparator-rejected` expects a range comparison in a vector search refused, as AWS once did; AWS now accepts it, and the checks added in v1.0.5 say so |
| `EmulatorBudget` | 11 | (see below) |
| `Other` | 1 | `dynamodb.ddb-ltr-resource-policy-naming-a-nonexistent-principal-rejected` names a principal that doesn't exist in a cloud with no IAM users or roles, which takes any |

Eight checks wait for their tables until `time_left() - 60` seconds, which is no time at all under
the runner's 60-second emulator budget, so they fail against any emulator:
`dynamodb.batch-write-item-and-delete-item-index-capacity-arms-follow-item-estate`,
`dynamodb.batch-write-item-capacity-per-table-entries-include-delete-requests`,
`dynamodb.batch-write-item-index-capacity-arms-mixed-sparse-lsi-item`,
`dynamodb.batch-write-item-oversized-gsi-partition-key-value-rejected-whole`,
`dynamodb.update-item-creates-and-grows-items-across-the-1kb-write-capacity-boundary`,
`dynamodb.update-item-gsi-key-move-recharges-an-all-projected-lsi`,
`dynamodb.update-item-gsi-partition-key-value-over-2048-bytes-rejected` and
`dynamodb.update-item-index-capacity-ladder-follows-key-vs-projected-change`. With a longer budget
the six added in v1.0.1 pass, and so does the rest of the first one.

The ninth, `dynamodb.ddb-wf-warm-throughput-defaults-applied`, waits for a new index until
`time_left() - 60` seconds with a floor of one second. That is shorter than the two seconds the
context gives an index build (`DynamoDbTransitionDelay`), so it gives up while the index is still
`CREATING`. Against the server, whose builds are instant by default, it passes.

Two more, added in v1.0.3, run out of time the same way:
`dynamodb.deleted-table-refuses-item-calls-and-its-name-returns-empty` waits for its deleted table
to go until `time_left() - 60` seconds, and
`dynamodb.restore-vector-index-override-attribute-name-length-bound` waits for each step until
`time_left() - 120` seconds. Both deadlines are already past under the 60-second budget, so they
give up while the table is still `DELETING` or `CREATING` (`DynamoDbTransitionDelay`).

Every port gets its Python check's verdict, except the 19 checks that call STS only for the
account id: they errored in Python, because the server has no STS, and pass here (among them
`dynamodb.resource-policy-explicit-deny-on-getitem-rejected-put-still-allowed`, since a table
policy's explicit Deny statements are enforced), and `dynamodb.ddb-wf-warm-throughput-defaults-applied`
above.

## S3 scope

The S3 ports cover S3 without the services around it, and its event notifications to SQS, SNS and
EventBridge: buckets (general purpose and directory buckets, with S3 Express sessions), objects,
ranges and conditional requests, multipart uploads, copies, renames and appends, checksums,
versioning, listing, tagging, Object Lock, ACLs and Object Ownership, bucket policies and Block
Public Access, presigned URLs, POST uploads and SigV4, CORS, website hosting, lifecycle,
replication, encryption and SSE-C, storage classes and restores, S3 Metadata and object
annotations, the stored-only bucket configurations, and notifications: 1740 of the 1826 checks in
`behavioral/s3`, `behavioral/s3__sqs`, `behavioral/s3__sns__sqs`, `behavioral/events__s3__sqs` and
`behavioral/events__s3`. 1725 pass and 15 are known gaps (see below).

The context gives the cloud the fidelity clients' secret (`SecretAccessKeys`: `test`/`test`), so
every S3 port runs with SigV4 verification on, as against AWS, and the checks about signatures,
presigned URLs and clock skew are graded. It sets `S3MetadataTableCreationDelay` to five seconds, so
a metadata configuration's tables are `CREATING` before they are `ACTIVE`. Each S3 client keeps its
S3 Express session credentials on the check's virtual clock.

`S3Fidelity*.cs` hold what the ports share: the checks' `_create_bucket` (a bucket in the check's
region, emptied of every version, delete marker and upload at cleanup), and raw requests for what
the .NET SDK doesn't surface where boto3 does: an error response's headers (`x-amz-delete-marker`,
`Allow`) and its extra members (`ArgumentName`, `BucketName`), refusals it answers as an empty
success (GetBucketPolicy's `NoSuchBucketPolicy`, a missing lifecycle, metrics, replication or website
configuration), requests it reorders or won't send (CompleteMultipartUpload sorts its parts, its XML
writer refuses some characters, it can't resolve an endpoint for some bucket names), and HEAD errors,
which botocore reports as `("404", "Not Found")`.

A check that creates a KMS key only to name its ARN in S3 requests, and grades S3's own answers, is
ported with a well-formed stand-in key ARN (`S3Fidelity.KmsKeyArn`), as IAM roles used only as setup
are. One that needs KMS itself to answer (an asymmetric or RSA key, UpdateObjectEncryption re-keying
an object) is not.

These 86 checks are not ported, because they need another service ([UPSTREAM.md](UPSTREAM.md)
gives each one's reason):

- **KMS keys** (41): asymmetric and RSA keys, UpdateObjectEncryption, and SSE-KMS replication.
- **CloudFormation stacks** (29).
- **S3 Control access points** (7): access points and their aliases and ARNs, made with `s3control`.
- **S3 Tables** (7): checks that grade the answer of an `s3tables` call about a metadata
  configuration's tables. Checks that call S3 Tables only to clean those tables up are ported
  without the cleanup.
- **Lambda functions, with IAM roles** (2): a notification to a Lambda function, and a website reached
  through one.

The 15 known gaps:

- **The runner's budget** (7, `FidelityGap.EmulatorBudget`): six restore checks wait less than
  the one minute an Expedited restore takes (the fastest AWS documents), and
  `s3.replication-prefix-rules-route-each-object-by-its-filter-whatever-the-priority` finds about 50
  seconds left for a round that needs a 10-second window and 45 seconds to spare.
- **Plain HTTP** (3, `FidelityGap.SecureTransport`): `aws:SecureTransport` is always true, so a
  deny-unless-TLS bucket policy doesn't lock out a client of the plain-HTTP server.
- **Object size** (2, `FidelityGap.S3ObjectSize`): the 5 GiB limits of CopyObject and UploadPartCopy
  (see [Known gaps](#known-gaps)).
- **No grant for EventBridge** (2, `FidelityGap.EventBridgeUngrantedTargets`): a queue with no
  policy still receives EventBridge's deliveries of S3 events, as for EventBridge's own checks.
- **Unknown access keys** (1, `FidelityGap.Other`): a request signed with an access key the cloud
  doesn't know is served rather than refused `InvalidAccessKeyId`, because signatures are checked
  only for the keys `SecretAccessKeys` names, so tests can sign with any key.

## IAM and STS scope

The IAM and STS ports cover what the library emulates of the two: users, groups, roles, instance
profiles, managed and inline policies, permissions boundaries, tags, access keys, policy document
validation, AssumeRole, session policies and session tags, GetSessionToken, GetFederationToken,
GetCallerIdentity and the Query wire protocol: 467 of the 836 checks in `behavioral/iam` (306) and
`behavioral/sts` (161). 462 pass and 5 are known gaps.

`IamFidelity*.cs` hold what the ports share: clients for a user's or session's credentials, a
refusal's parts, and form-encoded and presigned requests for what the .NET SDK hides or won't send.
The SDK's Roslyn analyzers reject some literals the checks send on purpose (a malformed ARN, a path
without slashes), so those values come from fields.

Unlike the other services' checks, the 369 that are not ported mostly wait for this library rather
than for another service ([UPSTREAM.md](UPSTREAM.md) gives each one's reason):

- **IAM and STS operations not implemented yet** (329): the policy simulator, MFA devices, SSH keys,
  certificates and service-specific credentials, the last-accessed, credential and account reports,
  SAML and OIDC providers with the AssumeRole operations that use them, login profiles and the
  password policy, service-linked roles, outbound web identity federation, workload identity,
  delegation requests, account aliases and settings, and AssumeRoot. Port them with the feature.
- **Another service** (40): Cognito (20), CloudFormation (9), EC2 and Systems Manager (6), Lambda
  (2), KMS (1), CloudTrail (1) and Secrets Manager (1).

The 5 known gaps:

- **Unknown credentials** (2, `FidelityGap.Other`): a request that is unsigned, or signed with an
  access key the cloud didn't issue, acts as the account's root user, so tests can sign with any key.
- **The refusal's wording** (3, `FidelityGap.Other`): `iam.untag-policy`,
  `sts.assume-role-session-tags-unicode-value-round-trip` and
  `sts.assume-role-session-policy-cannot-exceed-role-permissions-denied` expect an access denial
  without the pointer to its authorization details that the suite's other checks expect.

## Services together with IAM and STS

Checks in the directories that combine IAM or STS with another service call it as a user or an assumed
role, and grade what identity policies, permissions boundaries, session policies and resource policies
allow together. 68 of the 77 checks in `behavioral/iam__sts`, `iam__s3`, `iam__s3__sts`,
`iam__sqs__sts`, `iam__sns`, `iam__sqs`, `dynamodb__iam__sts`, `dynamodb__dynamodbstreams__iam__sts`,
`events__iam__sqs__sts` and `events__sts` are ported, and all pass. (`events__iam__sns__sqs__sts` and
`events__iam__sts` are counted in the [EventBridge scope](#eventbridge-scope).) What their ports share is
in `DynamoDbPolicyEstate.cs`, `S3ProfileEstate.cs` and `SqsRoleChecks.cs`.

The 9 that are not ported need the policy simulator (3), service-linked roles (2), MFA devices (1) or
account settings (1), which IAM doesn't emulate yet, CloudFormation (1) or the AWS CLI (1).

A few of these checks, and of those in `Iam`, `Sts` and `Sqs`, wait between their calls for longer than
the runner's 60 seconds, so they run with `FidelityContext.RealTimeBudgetMilliseconds`.

## Known gaps

A check we don't pass yet carries `[KnownFidelityGap(FidelityGap.X, "why")]` and is skipped, so the
suite stays green. To work on a gap, run the skipped tests too:

```bash
# Everything in the suite, known gaps included (they fail until fixed)
INMEMORYAWS_RUN_KNOWN_GAPS=1 dotnet run --project tests/InMemoryAws.Tests -c Release -- \
  --treenode-filter "/*/InMemoryAws.Tests.AwsEvaluationSuite.*/*/*"

# One service: .Sqs, .Sns, .SnsSqs, .Events, .EventsSqs, .EventsSnsSqs, .DynamoDb, .DynamoDbStreams, .DynamoDbDynamoDbStreams, .S3, .S3Sqs, .S3SnsSqs, .EventsS3Sqs, .EventsS3, .Iam, .Sts, or a combination: .IamSts, .IamS3, .DynamoDbIamSts, ...
INMEMORYAWS_RUN_KNOWN_GAPS=1 dotnet run --project tests/InMemoryAws.Tests -c Release -- \
  --treenode-filter "/*/InMemoryAws.Tests.AwsEvaluationSuite.Sns/*/*"

# One check
INMEMORYAWS_RUN_KNOWN_GAPS=1 dotnet run --project tests/InMemoryAws.Tests -c Release -- \
  --treenode-filter "/*/*/QueueLevelWaitTime/*"
```

Some root causes are out of reach by design:

- **`FidelityGap.S3ObjectSize`:** an S3 object's bytes are held in one array, so no object passes
  about 2 GiB, and the checks of CopyObject's and UploadPartCopy's 5 GiB limits can't build their
  sources. Don't run these with the others: they try to allocate several GiB before they fail.

## Virtual time

The checks wait out real SQS periods: visibility timeouts, delays, long polls, the 60-second
minimum retention, the five-minute deduplication interval. Each runs on virtual time instead,
so the whole suite takes seconds:

- **The clock:** the cloud's `TimeProvider` is a `FakeTimeProvider`. Checks wait and measure with
  `FidelityTime.Delay`, `FidelityTime.StartNew()` and `FidelityTime.UtcNow`, the virtual
  counterparts of `Task.Delay`, `Stopwatch.StartNew()` and `DateTimeOffset.UtcNow`.
- **What moves it:** time stands still while a check is working, and moves only while something
  waits on it: a `FidelityTime.Delay`, or a `ReceiveMessage` blocked in a long poll. Once the
  check is idle, `FidelityContext` moves the clock straight to the next thing due: the soonest
  pending delay or long-poll deadline, or the soonest timer of the cloud's (a visibility timeout,
  a delayed message, a scheduled rule, a delivery retry), which may wake the check first. So a
  five-minute wait takes no longer than a one-second one, and every wait ends exactly on time; a
  deadline that is due holds the clock until its waiter has run.
- **Idle & deterministic scheduling:** every check installs a per-test single-threaded FIFO
  `SynchronizationContext` (`DeterministicSyncContext`) so all `await` continuations and async
  `FidelityTime.Run` workers run in deterministic order without competing for the global thread
  pool. The check is idle when its FIFO queue is empty, no thread is running its code (counted via
  `ExecutionContext`), no synchronous `FidelityTime.Run` worker or tracked cloud background
  delivery (SNS HTTP, EventBridge API destinations/connections) is active, and every in-flight SDK
  call or raw request is a long poll blocked waiting (which stops counting as blocked the moment a
  message is handed to it). Because idle detection never polls `ThreadPool.PendingWorkItemCount`,
  parallel tests cannot starve each other's virtual clocks.
- **Workers:** start a check's concurrent workers (Python threads) with `FidelityTime.Run`, never
  `Task.Run`: async workers schedule onto the check's FIFO `SynchronizationContext`, and
  synchronous workers are tracked so the clock never advances while they run. Never block
  synchronously (`.Wait()`, `.Result`, `ManualResetEventSlim.Wait()`) inside an `async` check or
  async worker — use `TaskCompletionSource` or `AsyncBarrier`.
- **Request latency:** every request costs 1 ms of virtual time, standing in for the network round
  trip. Concurrent requests cooperatively yield to the back of the check's FIFO queue (zero
  real-time sleep) so concurrent workers take turns deterministically; a check whose workers must
  interleave (Python threads) runs them inside `ctx.Concurrently()`, where every request yields
  even when it is the only one currently in flight.
- **Polling:** a loop that polls with no wait in it (a receive that keeps finding a visible
  message, `WaitTimeSeconds` 0) only reaches its deadline a millisecond per request, thousands of
  requests a minute. Where the original leans on AWS's round trip to pace such a loop, the port
  waits between polls: `FidelityTime.Delay`, or a long poll whose wait is rounded up, not down.
- **Budgets and timeouts:** the runner's per-check budgets (`ctx.time_left()`) are in virtual
  time. Each test's `[Timeout]` is real time, and only stops a hung check.
- **Cancellation:** pass the test's `CancellationToken` to the `FidelityContext`. When the test is
  cancelled (its `[Timeout]`, or the run stopped), the check's requests (a blocked long poll
  included), `FidelityTime.Delay` and `FidelityTime.WaitAsync` throw, `FidelityTime.Run` workers not
  yet started never start, and the clock stops, so nothing of an abandoned check keeps running. A
  cancelled request still costs its latency, so a loop that retries every failure until a deadline
  on the clock still ends.

SNS runs on the same clock: deliveries to SQS happen during the Publish, and a FIFO topic's
five-minute deduplication window and its message archive are measured on the cloud's clock.
EventBridge does too: deliveries happen during PutEvents, and the clock drives replays and
scheduled rules. So does DynamoDB: time to live deletes, transaction token windows, stream
records' timestamps and point-in-time restore windows are all on the cloud's clock. The context sets
`DynamoDbVectorIndexCreationDelay` to ten seconds, so a vector index UpdateTable adds is `CREATING`
(allocating, then backfilling) for a while before it is `ACTIVE`, as the checks expect of AWS, and
`DynamoDbTransitionDelay` to two seconds, so tables are `CREATING`, `UPDATING` (a throughput or
billing-mode change, an index build) and `DELETING`, global indexes `CREATING` and `DELETING`, and
contributor insights `ENABLING` and `DISABLING`, long enough for a check to see each status and be
refused what AWS refuses meanwhile.

Write new waits with `FidelityTime`, never `Task.Delay` or `Stopwatch`: a real wait doesn't
move the cloud's clock, so whatever it waits for never happens. Wait for a task with a timeout
(Python's `event.wait(timeout)`) through `FidelityTime.WaitAsync(task, timeout)`, never
`Task.WhenAny(task, FidelityTime.Delay(timeout))`: that delay stays pending once the task is
done, and keeps the clock moving under the rest of the check whenever a busy machine pauses it.

Checks whose subject is timing (`timing:real-time` upstream) are in the `TimeBased` category.

When a fix makes a skipped test pass, delete its attribute. To find every test for one root cause,
grep for its `FidelityGap` value: `grep -rl "FidelityGap.SnsFifo" .`.
