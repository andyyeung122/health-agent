"use server";

import { cookies } from "next/headers";
import { redirect } from "next/navigation";
import { bffFetch, relayCookies } from "@/lib/bff";
import type { AuthState } from "@/components/AuthForm";

const unavailable = "We couldn't reach the sign-in service. Please try again in a minute.";

async function submitCredentials(path: string, form: FormData): Promise<AuthState> {
  let res: Response;
  try {
    res = await bffFetch(path, {
      method: "POST",
      headers: { "Content-Type": "application/json" },
      body: JSON.stringify({ email: form.get("email"), password: form.get("password") }),
    });
  } catch {
    return { error: unavailable };
  }

  if (res.ok) {
    await relayCookies(res);
    // 204: signed in. 200 { mfaRequired }: a code was emailed (the verify page arrives in I9b).
    redirect(res.status === 204 ? "/" : "/sign-in/verify");
  }
  if (res.status === 401) return { error: "Email or password is incorrect." };
  return { error: await problemMessage(res) };
}

// ProblemDetails from the BFF: the validation messages if any, otherwise the title.
async function problemMessage(res: Response): Promise<string> {
  const problem = await res.json().catch(() => null);
  const messages = Object.values<string[]>(problem?.errors ?? {}).flat();
  return messages.length > 0 ? messages.join(" ") : (problem?.title ?? unavailable);
}

export async function signIn(_: AuthState, form: FormData): Promise<AuthState> {
  return submitCredentials("/api/auth/sign-in", form);
}

export async function signUp(_: AuthState, form: FormData): Promise<AuthState> {
  return submitCredentials("/api/auth/sign-up", form);
}

// The form sends the session's CSRF token (rendered from /api/me) as a hidden field.
export async function signOut(form: FormData): Promise<void> {
  try {
    const res = await bffFetch("/api/auth/sign-out", {
      method: "POST",
      headers: { "X-CSRF-Token": String(form.get("csrfToken") ?? "") },
    });
    await relayCookies(res);
  } catch {
    // The BFF is unreachable: still drop the cookie below, so this browser is signed out.
  }
  (await cookies()).delete("ha_session");
  redirect("/sign-in");
}
