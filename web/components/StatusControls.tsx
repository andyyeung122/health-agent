"use client";

import { useActionState } from "react";
import type { BillStatus } from "@/lib/types";

export type StatusState = { error?: string; savedAmount?: string };

type Props = {
  billId: number;
  status: BillStatus;
  csrfToken: string;
  action: (state: StatusState, form: FormData) => Promise<StatusState>;
};

const NEXT: Partial<Record<BillStatus, BillStatus>> = { uploaded: "reviewing", reviewing: "negotiating", negotiating: "resolved" };
const label = (s: BillStatus) => s.charAt(0).toUpperCase() + s.slice(1);
const input = "mt-1 w-full rounded border border-black/20 px-3 py-2 dark:border-white/25 dark:bg-transparent";

// Spec decision 1: stands in for an advocate's console. The page shows it only when WebAPI says it's on.
export function StatusControls({ billId, status, csrfToken, action }: Props) {
  // The pressed button changes or goes away: move focus to the bill's progress (on the page), which also reads out the new status.
  const [state, formAction, pending] = useActionState(async (previous: StatusState, form: FormData) => {
    const result = await action(previous, form);
    if (!result.error) document.getElementById("bill-progress")?.focus();
    return result;
  }, {});
  const next = NEXT[status];
  if (!next) return null; // resolved: nothing more to do

  return (
    <section aria-labelledby="demo-controls" className="mt-8 max-w-lg rounded-lg border border-dashed border-black/30 p-4 dark:border-white/30">
      <h2 id="demo-controls" className="text-xl font-semibold">Demo controls</h2>
      <p className="mt-1 text-sm opacity-80">In the real service an advocate moves your bill forward. In this demo you can do it yourself.</p>

      <form action={formAction} className="mt-4 flex flex-wrap items-end gap-4">
        <input type="hidden" name="billId" value={billId} />
        <input type="hidden" name="csrfToken" value={csrfToken} />
        <input type="hidden" name="status" value={next} />
        {next !== "reviewing" && (
          <div>
            <label htmlFor="savedAmount" className="font-medium">Savings found (USD)</label>
            <input id="savedAmount" name="savedAmount" type="number" min="0" step="0.01" required={next === "resolved"}
              defaultValue={state.savedAmount} className={input} />
          </div>
        )}
        <button type="submit" disabled={pending} className="rounded bg-black px-4 py-2 font-medium text-white disabled:opacity-60 dark:bg-white dark:text-black">
          {`Move to ${label(next)}`}
        </button>
      </form>

      {state.error && (
        <p role="alert" className="mt-4 rounded border border-red-700 px-3 py-2 text-red-800 dark:text-red-300">{state.error}</p>
      )}
    </section>
  );
}
