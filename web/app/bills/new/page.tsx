import type { Metadata } from "next";
import { Suspense } from "react";
import { UploadBillForm } from "@/components/UploadBillForm";
import { uploadBill } from "@/app/actions/bills";
import { getCurrentUser } from "@/lib/session";

export const metadata: Metadata = {
  title: "Upload a bill · Health Agent",
};

export default function NewBillPage() {
  return (
    <section aria-labelledby="upload-bill">
      <h1 id="upload-bill" className="text-3xl font-bold">
        Upload a bill
      </h1>
      <p className="mt-2 max-w-lg text-muted">Enter the basic facts from the bill, then attach the PDF or a photo of it.</p>
      <div className="mt-6">
        <Suspense fallback={<p>Loading…</p>}>
          <Form />
        </Suspense>
      </div>
    </section>
  );
}

async function Form() {
  const user = await getCurrentUser(); // a rejected cookie goes back to sign-in
  return <UploadBillForm action={uploadBill} csrfToken={user.csrfToken} />;
}
