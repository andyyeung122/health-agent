import "server-only";
import { cookies } from "next/headers";
import { redirect } from "next/navigation";
import { cache } from "react";
import { bffFetch } from "./bff";

export type User = { email: string; csrfToken: string };

// The signed-in user, or null. Asks the BFF once per request (React cache), so the header and the page share it.
export const getUser = cache(async (): Promise<User | null> => {
  if (!(await cookies()).has("ha_session")) return null;
  const res = await bffFetch("/api/me");
  if (res.status === 401) return null;
  if (!res.ok) throw new Error(`HealthPortal responded ${res.status}`);
  return res.json();
});

// For pages that need a session: a missing or rejected cookie goes back to sign-in.
export async function getCurrentUser(): Promise<User> {
  return (await getUser()) ?? redirect("/session-expired");
}
