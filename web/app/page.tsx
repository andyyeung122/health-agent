import Link from "next/link";
import { Suspense } from "react";
import { BillTable } from "@/components/BillTable";
import { getBills } from "@/lib/bff";
import { getCurrentUser } from "@/lib/session";

// The heading ships in the prerendered shell; the bills are fetched per request and streamed in.
export default function Dashboard() {
  return (
    <section aria-labelledby="your-bills">
      <div className="flex flex-wrap items-baseline justify-between gap-4">
        <h1 id="your-bills" className="text-3xl font-semibold">
          Your bills
        </h1>
        <Link href="/bills/new" className="rounded bg-black px-4 py-2 font-medium text-white dark:bg-white dark:text-black">
          Upload a bill
        </Link>
      </div>
      <div className="mt-6">
        <Suspense fallback={<p>Loading your bills…</p>}>
          <Bills />
        </Suspense>
      </div>
    </section>
  );
}

async function Bills() {
  await getCurrentUser(); // a rejected cookie goes back to sign-in before any bills are asked for
  return <BillTable bills={await getBills()} />;
}
