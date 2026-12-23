"use client";

import Link from "next/link";
import { useActionState } from "react";
import { button, errorBox, input } from "@/components/styles";

export type AuthState = { error?: string };

type Props = {
  mode: "sign-in" | "sign-up";
  action: (state: AuthState, form: FormData) => Promise<AuthState>;
};

export function AuthForm({ mode, action }: Props) {
  const [state, formAction, pending] = useActionState(action, {});
  const signUp = mode === "sign-up";

  return (
    <form action={formAction} className="flex max-w-sm flex-col gap-4">
      <h1 className="text-3xl font-bold">{signUp ? "Create your account" : "Sign in"}</h1>

      <div>
        <label htmlFor="email" className="font-semibold">Email</label>
        <input id="email" name="email" type="email" autoComplete="email" required className={input} />
      </div>

      <div>
        <label htmlFor="password" className="font-semibold">Password</label>
        <input
          id="password"
          name="password"
          type="password"
          required
          autoComplete={signUp ? "new-password" : "current-password"}
          minLength={signUp ? 12 : undefined}
          aria-describedby={signUp ? "password-hint" : undefined}
          className={input}
        />
        {signUp && <p id="password-hint" className="mt-1 text-sm text-muted">At least 12 characters.</p>}
      </div>

      {state.error && (
        <p role="alert" className={errorBox}>
          {state.error}
        </p>
      )}

      <button
        type="submit"
        disabled={pending}
        className={button}
      >
        {pending ? "Please wait…" : signUp ? "Create account" : "Sign in"}
      </button>

      <p>
        {signUp ? "Already have an account? " : "New to Health Agent? "}
        <Link href={signUp ? "/sign-in" : "/sign-up"} className="underline">
          {signUp ? "Sign in" : "Create an account"}
        </Link>
      </p>
    </form>
  );
}
