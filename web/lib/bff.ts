import "server-only";
import { cookies } from "next/headers";
import { redirect } from "next/navigation";
import { parseSetCookie } from "./setCookie";
import type { Bill, BillDetail } from "./types";

// BFF_URL is runtime config (set by the container), so it's read per request, never at build time.
function bffUrl(path: string): string {
  const baseUrl = process.env.BFF_URL;
  if (!baseUrl) throw new Error("BFF_URL is not set");
  return `${baseUrl}${path}`;
}

// Calls HealthPortal with the browser's cookies. Runs only on the Next.js server.
export async function bffFetch(path: string, init: RequestInit = {}): Promise<Response> {
  const headers = new Headers(init.headers);
  headers.set("Cookie", (await cookies()).toString());
  return fetch(bffUrl(path), { ...init, headers, cache: "no-store" });
}

// Copies every cookie the BFF set (or cleared) onto the response to the browser.
export async function relayCookies(res: Response): Promise<void> {
  const store = await cookies();
  for (const header of res.headers.getSetCookie()) {
    const { name, value, options } = parseSetCookie(header);
    store.set(name, value, options);
  }
}

// One of my bills, or null when it doesn't exist or isn't mine (the BFF can't tell those apart either).
export async function getBill(id: string): Promise<BillDetail | null> {
  if (!/^\d{1,9}$/.test(id)) return null; // never let the URL segment shape the BFF path
  const res = await bffFetch(`/api/bills/${id}`);
  if (res.status === 401) redirect("/session-expired");
  if (res.status === 404) return null;
  if (!res.ok) throw new Error(`HealthPortal responded ${res.status}`);
  return res.json();
}

export async function getBills(): Promise<Bill[]> {
  const res = await bffFetch("/api/bills");
  if (res.status === 401) redirect("/session-expired");
  if (!res.ok) throw new Error(`HealthPortal responded ${res.status}`);
  return res.json();
}
