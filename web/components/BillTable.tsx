import Link from "next/link";
import type { Bill, BillStatus } from "@/lib/types";

const STEPS: BillStatus[] = ["uploaded", "reviewing", "negotiating", "resolved"];

export const usd = new Intl.NumberFormat("en-US", { style: "currency", currency: "USD" });
// serviceDate is a calendar date; format it in UTC so it never shifts a day in US time zones.
export const date = new Intl.DateTimeFormat("en-US", { dateStyle: "medium", timeZone: "UTC" });

export function Progress({ status }: { status: BillStatus }) {
  const step = STEPS.indexOf(status) + 1;
  const label = status.charAt(0).toUpperCase() + status.slice(1);
  return (
    <div className="min-w-40">
      <p className="text-sm">{`${label} · step ${step} of ${STEPS.length}`}</p>
      {/* The text above carries the meaning; the bar is decoration. */}
      <progress aria-hidden="true" value={step} max={STEPS.length} className="mt-1 h-2 w-full accent-emerald-600" />
    </div>
  );
}

export function BillTable({ bills }: { bills: Bill[] }) {
  if (bills.length === 0) {
    return (
      <div>
        <p>No bills yet.</p>
        <Link href="/bills/new" className="mt-2 inline-block underline">Upload your first bill</Link>
      </div>
    );
  }

  return (
    <div className="overflow-x-auto">
      <table className="w-full border-collapse text-left">
        <caption className="sr-only">Your bills, newest first</caption>
        <thead>
          <tr className="border-b border-black/10 text-sm dark:border-white/15">
            <th scope="col" className="py-2 pr-4 font-medium">Provider</th>
            <th scope="col" className="py-2 pr-4 font-medium">Date of service</th>
            <th scope="col" className="py-2 pr-4 text-right font-medium">Billed</th>
            <th scope="col" className="py-2 pr-4 text-right font-medium">Saved</th>
            <th scope="col" className="py-2 font-medium">Progress</th>
          </tr>
        </thead>
        <tbody>
          {bills.map((bill) => (
            <tr key={bill.id} className="border-b border-black/5 align-top dark:border-white/10">
              <td className="py-3 pr-4">
                <Link href={`/bills/${bill.id}`} className="font-medium underline">{bill.providerName}</Link>
                <p className="text-sm opacity-70">{bill.description}</p>
              </td>
              <td className="py-3 pr-4 whitespace-nowrap">{date.format(new Date(bill.serviceDate))}</td>
              <td className="py-3 pr-4 text-right tabular-nums">{usd.format(bill.billedAmount)}</td>
              <td className="py-3 pr-4 text-right tabular-nums">
                {bill.savedAmount === null ? "—" : usd.format(bill.savedAmount)}
              </td>
              <td className="py-3">
                <Progress status={bill.status} />
              </td>
            </tr>
          ))}
        </tbody>
      </table>
    </div>
  );
}
