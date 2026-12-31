import { Button } from "@/components/ui/button";
import {
  Table,
  TableHeader,
  TableBody,
  TableHead,
  TableRow,
  TableCell,
} from "@/components/ui/table";
import type { CloudState } from "@/types";
import { scopeQuery } from "@/lib/utils";
import { formatTime, simplifyArn } from "@/utils/format";

interface IamAuditViewProps {
  state: CloudState;
  account: string | null;
}

/** What IAM refused in the account, or would if the server ran with --iam-enforcement strict. */
export function IamAuditView({ state, account }: IamAuditViewProps) {
  const strict = state.iamEnforcement === "Strict";
  const entries = state.iamAudit;
  const unlisted = state.iamAuditCount - entries.length;

  const clear = () =>
    fetch(`/_ui/api/iam-audit${scopeQuery(account, null)}`, { method: "DELETE" });

  return (
    <>
      <div className="flex items-center justify-between px-5 py-3 border-b border-border">
        <span className="text-xs text-muted-foreground">
          {strict
            ? "Refused, as IAM is enforced."
            : "Let through, but refused with --iam-enforcement strict."}
          {unlisted > 0 && ` The latest ${entries.length} are shown.`}
          {state.iamAuditDropped > 0 &&
            ` The audit is full: ${state.iamAuditDropped} more weren't kept.`}
        </span>
        <Button
          variant="outline"
          size="xs"
          disabled={entries.length === 0}
          onClick={clear}
        >
          Clear
        </Button>
      </div>

      <div className="flex-1 overflow-auto">
        {entries.length === 0 ? (
          <div className="flex items-center justify-center h-[200px] text-sm text-muted-foreground">
            {strict
              ? "IAM has refused nothing."
              : "Nothing here would be refused."}
          </div>
        ) : (
          <Table>
            <TableHeader className="sticky top-0 bg-card z-[1]">
              <TableRow>
                <TableHead className="w-[90px] text-[11px] uppercase tracking-wide">
                  Last seen
                </TableHead>
                <TableHead className="w-[50px] text-[11px] uppercase tracking-wide">
                  Count
                </TableHead>
                <TableHead className="w-[200px] text-[11px] uppercase tracking-wide">
                  Who
                </TableHead>
                <TableHead className="w-[180px] text-[11px] uppercase tracking-wide">
                  Action
                </TableHead>
                <TableHead className="w-[220px] text-[11px] uppercase tracking-wide">
                  Resource
                </TableHead>
                <TableHead className="text-[11px] uppercase tracking-wide">
                  Why
                </TableHead>
              </TableRow>
            </TableHeader>
            <TableBody>
              {entries.map((entry) => (
                <TableRow
                  key={`${entry.principal} ${entry.action} ${entry.resource} ${entry.reason}`}
                >
                  <TableCell className="font-mono text-[11px] text-muted-foreground whitespace-nowrap">
                    {formatTime(entry.lastSeen)}
                  </TableCell>
                  <TableCell className="text-xs">{entry.count}</TableCell>
                  <TableCell
                    className="font-mono text-[11px] max-w-[200px] truncate"
                    title={entry.principal}
                  >
                    {simplifyArn(entry.principal)}
                  </TableCell>
                  <TableCell className="text-foreground font-medium text-xs">
                    {entry.action ?? "\u2014"}
                  </TableCell>
                  <TableCell
                    className="font-mono text-[11px] text-muted-foreground max-w-[220px] truncate"
                    title={entry.resource}
                  >
                    {simplifyArn(entry.resource)}
                  </TableCell>
                  <TableCell className="text-xs text-muted-foreground whitespace-normal">
                    {entry.reason}
                  </TableCell>
                </TableRow>
              ))}
            </TableBody>
          </Table>
        )}
      </div>
    </>
  );
}
