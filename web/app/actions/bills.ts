"use server";

import { redirect } from "next/navigation";
import { bffFetch } from "@/lib/bff";
import { problemMessage } from "@/lib/problem";
import type { UploadState, UploadValues } from "@/components/UploadBillForm";

const unavailable = "We couldn't reach the bills service. Please try again in a minute.";

export async function uploadBill(_: UploadState, form: FormData): Promise<UploadState> {
  const text = (name: string) => String(form.get(name) ?? "");
  const values: UploadValues = {
    providerName: text("providerName"),
    description: text("description"),
    serviceDate: text("serviceDate"),
    billedAmount: text("billedAmount"),
  };
  // Only the fields WebAPI expects; fetch sets the multipart Content-Type and boundary.
  const body = new FormData();
  for (const [name, value] of Object.entries(values)) body.append(name, value);
  const file = form.get("file");
  if (file instanceof File) body.append("file", file);

  let res: Response;
  try {
    res = await bffFetch("/api/bills", { method: "POST", headers: { "X-CSRF-Token": text("csrfToken") }, body });
  } catch (error) {
    console.error("HealthPortal request failed", error); // the error carries the URL, never the form data
    return { error: unavailable, values };
  }

  if (res.status === 201) {
    const { id } = await res.json();
    redirect(`/bills/${id}`);
  }
  if (res.status === 401) redirect("/session-expired");
  return { error: await problemMessage(res, unavailable), values };
}
