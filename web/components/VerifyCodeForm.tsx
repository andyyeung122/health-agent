"use client";

import { useActionState } from "react";
import { button, errorBox, input } from "@/components/styles";

export type VerifyState = { error?: string; message?: string };

type Props = {
  // Gets intent=verify or intent=resend from the button that was pressed.
  action: (state: VerifyState, form: FormData) => Promise<VerifyState>;
};

export function VerifyCodeForm({ action }: Props) {
  const [state, formAction, pending] = useActionState(action, {});

  return (
    <form action={formAction} className="flex max-w-sm flex-col gap-4">
      <h1 className="text-3xl font-bold">Check your email</h1>
      <p>We sent an 8-character sign-in code to your email. It expires in 10 minutes.</p>

      <div>
        <label htmlFor="code" className="font-semibold">Sign-in code</label>
        <input
          id="code"
          name="code"
          required
          autoComplete="one-time-code"
          autoCapitalize="characters"
          spellCheck={false}
          maxLength={16}
          className={`${input} text-xl tracking-widest uppercase tabular-nums`}
        />
      </div>

      <label className="flex items-center gap-2">
        <input type="checkbox" name="trustDevice" defaultChecked className="size-4 accent-ink" />
        Trust this device for 30 days
      </label>

      {state.error && (
        <p role="alert" className={errorBox}>
          {state.error}
        </p>
      )}
      {state.message && <p role="status">{state.message}</p>}

      <button
        type="submit"
        name="intent"
        value="verify"
        disabled={pending}
        className={button}
      >
        {pending ? "Please wait…" : "Verify"}
      </button>
      {/* formNoValidate: asking for a new code mustn't require typing the old one. */}
      <button type="submit" name="intent" value="resend" formNoValidate disabled={pending} className="cursor-pointer self-start underline disabled:opacity-60">
        Send a new code
      </button>
    </form>
  );
}
