"use server";

import { refresh } from "next/cache";
import { redirect } from "next/navigation";
import { bffFetch } from "@/lib/bff";
import { problemMessage } from "@/lib/problem";
import type { UploadState, UploadValues } from "@/components/UploadBillForm";
import type { LineItemState } from "@/components/LineItems";
import type { StatusState } from "@/components/StatusControls";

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

// Changes to a bill (line items, status): send to the BFF, then refresh the bill page, or return the error for the form.
async function changeBill(form: FormData, path: string, init: RequestInit): Promise<{ error?: string }> {
  const billId = String(form.get("billId") ?? "");
  const itemId = String(form.get("itemId") ?? "");
  if (!/^\d+$/.test(billId) || (path.includes("{item}") && !/^\d+$/.test(itemId))) return { error: "That bill or line item doesn't exist." };
  const headers = new Headers(init.headers);
  headers.set("X-CSRF-Token", String(form.get("csrfToken") ?? ""));

  let res: Response;
  try {
    res = await bffFetch(path.replace("{bill}", billId).replace("{item}", itemId), { ...init, headers });
  } catch (error) {
    console.error("HealthPortal request failed", error); // the error carries the URL, never the form data
    return { error: unavailable };
  }
  if (res.status === 401) redirect("/session-expired");
  if (res.ok) {
    refresh();
    return {};
  }
  return { error: await problemMessage(res, unavailable) };
}

// A number for WebAPI; null (not NaN) when empty or not a number, so it answers with its own message.
const amountOrNull = (text: string) => (text.trim() === "" || !Number.isFinite(Number(text)) ? null : Number(text));

export async function addLineItem(_: LineItemState, form: FormData): Promise<LineItemState> {
  const values = { description: String(form.get("description") ?? ""), amount: String(form.get("amount") ?? "") };
  const result = await changeBill(form, "/api/bills/{bill}/line-items", {
    method: "POST",
    headers: { "Content-Type": "application/json" },
    body: JSON.stringify({ description: values.description, amount: amountOrNull(values.amount) }),
  });
  return result.error ? { ...result, values } : result;
}

export async function removeLineItem(_: LineItemState, form: FormData): Promise<LineItemState> {
  return changeBill(form, "/api/bills/{bill}/line-items/{item}", { method: "DELETE" });
}

export async function advanceStatus(_: StatusState, form: FormData): Promise<StatusState> {
  const savedAmount = String(form.get("savedAmount") ?? "");
  const result = await changeBill(form, "/api/bills/{bill}/status", {
    method: "PATCH",
    headers: { "Content-Type": "application/json" },
    body: JSON.stringify({ status: String(form.get("status") ?? ""), savedAmount: amountOrNull(savedAmount) }),
  });
  return result.error ? { ...result, savedAmount } : result;
}
