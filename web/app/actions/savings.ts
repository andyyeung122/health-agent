"use server";

import { redirect } from "next/navigation";
import { bffFetch } from "@/lib/bff";
import { problemMessage } from "@/lib/problem";
import type { HospitalState } from "@/components/HospitalSearch";
import type { ChargeState } from "@/components/ChargeCheck";
import type { MedicineState } from "@/components/MedicineSearch";

const unavailable = "We couldn't search right now. Please try again in a minute.";

// One lookup. Sends only the named fields, in the body: search terms never go in an address.
async function lookup<T>(path: string, form: FormData, fields: string[]): Promise<{ result?: T; error?: string }> {
  let res: Response;
  try {
    res = await bffFetch(`/api/savings/${path}`, {
      method: "POST",
      headers: { "X-CSRF-Token": String(form.get("csrfToken") ?? ""), "Content-Type": "application/json" },
      body: JSON.stringify(Object.fromEntries(fields.map((name) => [name, String(form.get(name) ?? "")]))),
    });
  } catch (error) {
    console.error("HealthPortal request failed", error); // the error carries the URL, never the form data
    return { error: unavailable };
  }
  if (res.status === 401) redirect("/session-expired");
  return res.ok ? { result: await res.json() } : { error: await problemMessage(res, unavailable) };
}

export async function findHospitals(_: HospitalState, form: FormData): Promise<HospitalState> {
  return lookup("hospitals", form, ["name", "state"]);
}

export async function findMedicine(_: MedicineState, form: FormData): Promise<MedicineState> {
  return lookup("medicines", form, ["name"]);
}

export async function checkCharge(_: ChargeState, form: FormData): Promise<ChargeState> {
  // Echoed back so the result keeps naming the state it is for, even if the form changes afterwards.
  return { ...(await lookup<ChargeState["result"] & object>("charges", form, ["code", "state", "setting"])), searched: {
    code: String(form.get("code") ?? "").trim().toUpperCase(), state: String(form.get("state") ?? ""), setting: String(form.get("setting") ?? ""),
  } };
}
