"use client";

import { useActionState } from "react";

export type VerifyState = { error?: string; message?: string };

type Props = {
  // Gets intent=verify or intent=resend from the button that was pressed.
  action: (state: VerifyState, form: FormData) => Promise<VerifyState>;
};

export function VerifyCodeForm({ action }: Props) {
  const [state, formAction, pending] = useActionState(action, {});

  return (
    <form action={formAction} className="mx-auto flex max-w-sm flex-col gap-4">
      <h1 className="text-3xl font-semibold">Check your email</h1>
      <p>We sent an 8-character sign-in code to your email. It expires in 10 minutes.</p>

      <div>
        <label htmlFor="code" className="font-medium">Sign-in code</label>
        <input
          id="code"
          name="code"
          required
          autoComplete="one-time-code"
          autoCapitalize="characters"
          spellCheck={false}
          maxLength={16}
          className="mt-1 w-full rounded border border-black/20 px-3 py-2 font-mono tracking-widest uppercase dark:border-white/25 dark:bg-transparent"
        />
      </div>

      <label className="flex items-center gap-2">
        <input type="checkbox" name="trustDevice" defaultChecked />
        Trust this device for 30 days
      </label>

      {state.error && (
        <p role="alert" className="rounded border border-red-700 px-3 py-2 text-red-800 dark:text-red-300">
          {state.error}
        </p>
      )}
      {state.message && <p role="status">{state.message}</p>}

      <button
        type="submit"
        name="intent"
        value="verify"
        disabled={pending}
        className="rounded bg-black px-4 py-2 font-medium text-white disabled:opacity-60 dark:bg-white dark:text-black"
      >
        {pending ? "Please wait…" : "Verify"}
      </button>
      {/* formNoValidate: asking for a new code mustn't require typing the old one. */}
      <button type="submit" name="intent" value="resend" formNoValidate disabled={pending} className="underline">
        Send a new code
      </button>
    </form>
  );
}
