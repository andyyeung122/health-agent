import Link from "next/link";
import type { Bill, BillStatus } from "@/lib/types";

const STEPS: BillStatus[] = ["uploaded", "reviewing", "negotiating", "resolved"];

export const usd = new Intl.NumberFormat("en-US", { style: "currency", currency: "USD" });
// serviceDate is a calendar date; format it in UTC so it never shifts a day in US time zones.
export const date = new Intl.DateTimeFormat("en-US", { dateStyle: "medium", timeZone: "UTC" });

const label = (status: BillStatus) => status.charAt(0).toUpperCase() + status.slice(1);

// `named` writes each step's name under the track, where there is room for it.
export function Progress({ status, named = false }: { status: BillStatus; named?: boolean }) {
  const current = STEPS.indexOf(status);
  const segment = (i: number) => {
    if (status === "resolved") return "bg-saved";
    if (i < current) return "bg-ink";
    return i === current ? "border-2 border-ink" : "bg-rule";
  };
  return (
    <div className="min-w-44">
      <p className={named ? "font-semibold" : "text-sm"}>{`Step ${current + 1} of ${STEPS.length}: ${label(status)}`}</p>
      {/* The text above carries the meaning; the track is decoration. */}
      <div aria-hidden="true" className="mt-1.5 grid grid-cols-4 gap-1">
        {STEPS.map((step, i) => (
          <div key={step}>
            <div className={`h-2.5 rounded-xs ${segment(i)}`} />
            {named && <p className={`mt-1 text-sm max-sm:hidden ${i === current ? "font-bold" : i > current ? "text-muted" : ""}`}>{label(step)}</p>}
          </div>
        ))}
      </div>
    </div>
  );
}

export function BillTable({ bills }: { bills: Bill[] }) {
  if (bills.length === 0) {
    return (
      <div className="border-t border-rule pt-6">
        <p className="text-xl font-semibold">No bills yet.</p>
        <Link href="/bills/new" className="mt-3 inline-block underline">Upload your first bill</Link>
      </div>
    );
  }

  // Below 640px each row becomes a block. Changing `display` can drop table semantics, hence the explicit roles.
  const head = "py-2 pr-6 font-semibold";
  const amount = "tabular-nums sm:py-4 sm:pr-6 sm:text-right";
  const phoneLabel = "text-muted sm:hidden";
  return (
    <table role="table" className="w-full border-collapse text-left max-sm:block">
      <caption className="sr-only">Your bills, newest first</caption>
      <thead role="rowgroup" className="max-sm:sr-only">
        <tr role="row" className="border-b border-ink text-sm">
          <th role="columnheader" scope="col" className={head}>Provider</th>
          <th role="columnheader" scope="col" className={head}>Date of service</th>
          <th role="columnheader" scope="col" className={`${head} text-right`}>Billed</th>
          <th role="columnheader" scope="col" className={`${head} text-right`}>Saved</th>
          <th role="columnheader" scope="col" className="py-2 font-semibold">Progress</th>
        </tr>
      </thead>
      <tbody role="rowgroup" className="max-sm:block max-sm:border-t max-sm:border-ink">
        {bills.map((bill) => (
          <tr role="row" key={bill.id} className="border-b border-rule align-top max-sm:flex max-sm:flex-wrap max-sm:gap-x-5 max-sm:gap-y-1 max-sm:py-4">
            <td role="cell" className="wrap-anywhere max-sm:w-full sm:py-4 sm:pr-6">
              <Link href={`/bills/${bill.id}`} className="font-semibold underline">{bill.providerName}</Link>
              <p className="text-sm text-muted">{bill.description}</p>
            </td>
            <td role="cell" className="whitespace-nowrap max-sm:w-full sm:py-4 sm:pr-6">{date.format(new Date(bill.serviceDate))}</td>
            <td role="cell" className={amount}><span className={phoneLabel}>Billed </span>{usd.format(bill.billedAmount)}</td>
            <td role="cell" className={`${amount} ${bill.savedAmount ? "font-semibold text-saved" : ""}`}>
              <span className={`${phoneLabel} font-normal`}>Saved </span>{bill.savedAmount === null ? "—" : usd.format(bill.savedAmount)}
            </td>
            <td role="cell" className="max-sm:mt-1 max-sm:w-full sm:py-4">
              <Progress status={bill.status} />
            </td>
          </tr>
        ))}
      </tbody>
    </table>
  );
}
