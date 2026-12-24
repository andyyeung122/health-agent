import type { Metadata } from "next";
import Link from "next/link";
import { notFound } from "next/navigation";
import { Suspense } from "react";
import { BillAmounts } from "@/components/BillAmounts";
import { Progress, date } from "@/components/BillTable";
import { LineItems } from "@/components/LineItems";
import { button } from "@/components/styles";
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
    <article aria-labelledby="bill-title" className="max-w-160">
      <h1 id="bill-title" className="text-3xl font-bold wrap-anywhere">{bill.providerName}</h1>
      <p className="mt-1 text-muted wrap-anywhere">{`${bill.description} · ${date.format(new Date(bill.serviceDate))}`}</p>

      <BillAmounts billed={bill.billedAmount} saved={bill.savedAmount} status={bill.status} />

      {/* StatusControls moves focus here after a change. */}
      <div id="bill-progress" tabIndex={-1} className="mt-8"><Progress status={bill.status} named /></div>

      <p className="mt-6"><Link href={`/bills/${bill.id}/savings`} className={button}>Look for savings</Link></p>

      {/* A plain link: the route answers with an attachment, so the browser downloads it. */}
      <a href={`/bills/${bill.id}/file`} className="mt-6 inline-block underline">Download the bill you uploaded</a>

      <LineItems billId={bill.id} items={bill.lineItems} editable={bill.status === "uploaded"} csrfToken={user.csrfToken}
        add={addLineItem} remove={removeLineItem} />

      {bill.demoControls && <StatusControls billId={bill.id} status={bill.status} csrfToken={user.csrfToken} action={advanceStatus} />}
    </article>
  );
}
