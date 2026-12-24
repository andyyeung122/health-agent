import type { Metadata } from "next";
import Link from "next/link";
import { notFound } from "next/navigation";
import { Suspense } from "react";
import { ChargeCheck } from "@/components/ChargeCheck";
import { HospitalSearch } from "@/components/HospitalSearch";
import { checkCharge, findHospitals } from "@/app/actions/savings";
import { getBill } from "@/lib/bff";
import { getCurrentUser } from "@/lib/session";

export const metadata: Metadata = {
  title: "Look for savings · Health Agent",
};

export default function SavingsPage({ params }: PageProps<"/bills/[id]/savings">) {
  return (
    <Suspense fallback={<p>Loading the bill…</p>}>
      <Savings params={params} />
    </Suspense>
  );
}

async function Savings({ params }: { params: PageProps<"/bills/[id]/savings">["params"] }) {
  const { id } = await params;
  const user = await getCurrentUser(); // a rejected cookie goes back to sign-in
  const bill = await getBill(id);
  if (!bill) notFound();

  return (
    <article aria-labelledby="savings-title" className="max-w-160">
      <h1 id="savings-title" className="text-3xl font-bold">Look for savings</h1>
      <p className="mt-1 text-muted wrap-anywhere">For <Link href={`/bills/${bill.id}`} className="underline">{bill.providerName}</Link></p>
      <p className="mt-4">
        These searches use public government data. They give you facts to bring to the billing office. They don&apos;t change your bill, and we don&apos;t save them.
      </p>
      <HospitalSearch providerName={bill.providerName} csrfToken={user.csrfToken} action={findHospitals} />
      <ChargeCheck items={bill.lineItems} csrfToken={user.csrfToken} action={checkCharge} />
    </article>
  );
}
