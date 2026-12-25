import type { Metadata } from "next";
import { Suspense } from "react";
import { MedicineSearch } from "@/components/MedicineSearch";
import { findMedicine } from "@/app/actions/savings";
import { getCurrentUser } from "@/lib/session";

export const metadata: Metadata = {
  title: "Medicines · Health Agent",
};

export default function MedicinesPage() {
  return (
    <section aria-labelledby="medicines" className="max-w-160">
      <h1 id="medicines" className="text-3xl font-bold">Is there a cheaper generic?</h1>
      <p className="mt-2">
        Look up a medicine, prescription or over the counter. You&apos;ll see its generic and what pharmacies pay for it. We don&apos;t save your searches.
      </p>
      <Suspense fallback={<p className="mt-6">Loading…</p>}>
        <Search />
      </Suspense>
      <p className="mt-10 border-t border-rule pt-4 text-sm text-muted">
        This product uses publicly available data from the U.S. National Library of Medicine (NLM), National Institutes of Health, Department of Health and
        Human Services; NLM is not responsible for the product and does not endorse or recommend this or any other product.
      </p>
    </section>
  );
}

async function Search() {
  const user = await getCurrentUser();
  return <MedicineSearch csrfToken={user.csrfToken} action={findMedicine} />;
}
