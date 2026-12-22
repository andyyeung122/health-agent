import type { Metadata } from "next";
import { notFound } from "next/navigation";
import { Suspense } from "react";
import { Progress, date, usd } from "@/components/BillTable";
import { LineItems } from "@/components/LineItems";
import { StatusControls } from "@/components/StatusControls";
import { addLineItem, advanceStatus, removeLineItem } from "@/app/actions/bills";
import { getBill } from "@/lib/bff";
import { getCurrentUser } from "@/lib/session";

export const metadata: Metadata = {
  title: "Bill · Health Agent",
};

export default function BillPage({ params }: PageProps<"/bills/[id]">) {
  return (
    <Suspense fallback={<p>Loading the bill…</p>}>
      <BillDetails params={params} />
    </Suspense>
  );
}

async function BillDetails({ params }: { params: PageProps<"/bills/[id]">["params"] }) {
  const { id } = await params;
  const user = await getCurrentUser(); // a rejected cookie goes back to sign-in
  const bill = await getBill(id);
  if (!bill) notFound(); // missing and someone else's look the same

  return (
    <article aria-labelledby="bill-title">
      <h1 id="bill-title" className="text-3xl font-semibold">{bill.providerName}</h1>
      <p className="mt-1 opacity-80">{bill.description}</p>

      <dl className="mt-6 grid max-w-lg grid-cols-[auto_1fr] gap-x-6 gap-y-2">
        <dt className="font-medium">Date of service</dt>
        <dd>{date.format(new Date(bill.serviceDate))}</dd>
        <dt className="font-medium">Billed</dt>
        <dd className="tabular-nums">{usd.format(bill.billedAmount)}</dd>
        <dt className="font-medium">Saved</dt>
        <dd className="tabular-nums">{bill.savedAmount === null ? "Nothing yet" : usd.format(bill.savedAmount)}</dd>
        <dt className="font-medium">Progress</dt>
        <dd id="bill-progress" tabIndex={-1}><Progress status={bill.status} /></dd>
      </dl>

      {/* A plain link: the route answers with an attachment, so the browser downloads it. */}
      <a href={`/bills/${bill.id}/file`} className="mt-6 inline-block underline">Download the bill you uploaded</a>

      <LineItems billId={bill.id} items={bill.lineItems} editable={bill.status === "uploaded"} csrfToken={user.csrfToken}
        add={addLineItem} remove={removeLineItem} />

      {bill.demoControls && <StatusControls billId={bill.id} status={bill.status} csrfToken={user.csrfToken} action={advanceStatus} />}
    </article>
  );
}
