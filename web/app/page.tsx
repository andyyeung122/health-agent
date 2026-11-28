import { Suspense } from "react";
import { BillTable } from "@/components/BillTable";
import { getBills } from "@/lib/bff";

// The heading ships in the prerendered shell; the bills are fetched per request and streamed in.
export default function Dashboard() {
  return (
    <section aria-labelledby="your-bills">
      <h1 id="your-bills" className="text-3xl font-semibold">
        Your bills
      </h1>
      <div className="mt-6">
        <Suspense fallback={<p>Loading your bills…</p>}>
          <Bills />
        </Suspense>
      </div>
    </section>
  );
}

async function Bills() {
  return <BillTable bills={await getBills()} />;
}
