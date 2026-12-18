"use server";

import { cookies } from "next/headers";
import { redirect } from "next/navigation";
import { bffFetch, relayCookies } from "@/lib/bff";
import type { AuthState } from "@/components/AuthForm";
import type { VerifyState } from "@/components/VerifyCodeForm";

const unavailable = "We couldn't reach the sign-in service. Please try again in a minute.";

async function submitCredentials(path: string, form: FormData): Promise<AuthState> {
  let res: Response;
  try {
    res = await bffFetch(path, {
      method: "POST",
      headers: { "Content-Type": "application/json" },
      body: JSON.stringify({ email: form.get("email"), password: form.get("password") }),
    });
  } catch (error) {
    console.error("HealthPortal request failed", error); // the error carries the URL, never the form data
    return { error: unavailable };
  }

  if (res.ok) {
    await relayCookies(res);
    // 204: signed in (trusted device). 200 { mfaRequired }: a code was emailed; ha_mfa now says which.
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

const expired = "This sign-in has expired. Please sign in again.";

// One form, two buttons: intent=verify checks the code, intent=resend emails a new one.
export async function verifyCode(_: VerifyState, form: FormData): Promise<VerifyState> {
  const resend = form.get("intent") === "resend";
  let res: Response;
  try {
    res = resend
      ? await bffFetch("/api/auth/mfa/resend", { method: "POST" })
      : await bffFetch("/api/auth/mfa/verify", {
          method: "POST",
          headers: { "Content-Type": "application/json" },
          body: JSON.stringify({ code: form.get("code"), trustDevice: form.get("trustDevice") === "on" }),
        });
  } catch (error) {
    console.error("HealthPortal request failed", error); // the error carries the URL, never the form data
    return { error: unavailable };
  }

  if (resend) {
    if (res.ok) return { message: "We sent you a new code. The old one no longer works." };
    if (res.status === 429) return { error: "Please wait a minute before asking for another code." };
    if (res.status === 401) return { error: expired };
    return { error: await problemMessage(res) };
  }
  if (res.ok) {
    await relayCookies(res); // ha_session (+ ha_device), and the cleared ha_mfa
    redirect("/");
  }
  if (res.status === 401) return { error: "That code is incorrect or has expired." };
  return { error: await problemMessage(res) };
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
