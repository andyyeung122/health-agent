"use client";

import Link from "next/link";
import { useActionState } from "react";

export type AuthState = { error?: string };

type Props = {
  mode: "sign-in" | "sign-up";
  action: (state: AuthState, form: FormData) => Promise<AuthState>;
};

const input = "mt-1 w-full rounded border border-black/20 px-3 py-2 dark:border-white/25 dark:bg-transparent";

export function AuthForm({ mode, action }: Props) {
  const [state, formAction, pending] = useActionState(action, {});
  const signUp = mode === "sign-up";

  return (
    <form action={formAction} className="mx-auto flex max-w-sm flex-col gap-4">
      <h1 className="text-3xl font-semibold">{signUp ? "Create your account" : "Sign in"}</h1>

      <div>
        <label htmlFor="email" className="font-medium">Email</label>
        <input id="email" name="email" type="email" autoComplete="email" required className={input} />
      </div>

      <div>
        <label htmlFor="password" className="font-medium">Password</label>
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
        {signUp && <p id="password-hint" className="mt-1 text-sm opacity-75">At least 12 characters.</p>}
      </div>

      {state.error && (
        <p role="alert" className="rounded border border-red-700 px-3 py-2 text-red-800 dark:text-red-300">
          {state.error}
        </p>
      )}

      <button
        type="submit"
        disabled={pending}
        className="rounded bg-black px-4 py-2 font-medium text-white disabled:opacity-60 dark:bg-white dark:text-black"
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
