"use client";

import { useActionState, useRef } from "react";
import { usd } from "@/components/BillTable";
import type { LineItem } from "@/lib/types";

export type LineItemState = { error?: string; values?: { description: string; amount: string } };
type Action = (state: LineItemState, form: FormData) => Promise<LineItemState>;

type Props = {
  billId: number;
  items: LineItem[];
  editable: boolean; // only while the bill is `uploaded`
  csrfToken: string;
  add: Action;
  remove: Action;
};

const input = "mt-1 w-full rounded border border-black/20 px-3 py-2 dark:border-white/25 dark:bg-transparent";

export function LineItems({ billId, items, editable, csrfToken, add, remove }: Props) {
  const [added, addAction, adding] = useActionState(add, {});
  const heading = useRef<HTMLHeadingElement>(null);
  // The pressed Remove button goes away with its row: put focus somewhere near instead of the page body.
  const [removed, removeAction, removing] = useActionState(async (state: LineItemState, form: FormData) => {
    const result = await remove(state, form);
    if (!result.error) heading.current?.focus();
    return result;
  }, {});
  const error = added.error ?? removed.error;
  // Whole cents, so the total never shows floating-point noise.
  const total = items.reduce((cents, item) => cents + Math.round(item.amount * 100), 0) / 100;
  const hidden = (
    <>
      <input type="hidden" name="billId" value={billId} />
      <input type="hidden" name="csrfToken" value={csrfToken} />
    </>
  );

  return (
    <section aria-labelledby="line-items" className="mt-8 max-w-lg">
      <h2 id="line-items" ref={heading} tabIndex={-1} className="text-xl font-semibold">Line items</h2>

      {items.length === 0 ? (
        <p className="mt-2">No line items yet.</p>
      ) : (
        <table className="mt-2 w-full border-collapse text-left">
          <thead>
            <tr className="border-b border-black/10 text-sm dark:border-white/15">
              <th scope="col" className="py-2 pr-4 font-medium">Charge</th>
              <th scope="col" className="py-2 pr-4 text-right font-medium">Amount</th>
              {editable && <th scope="col" className="py-2"><span className="sr-only">Actions</span></th>}
            </tr>
          </thead>
          <tbody>
            {items.map((item) => (
              <tr key={item.id} className="border-b border-black/5 dark:border-white/10">
                <td className="py-2 pr-4">{item.description}</td>
                <td className="py-2 pr-4 text-right tabular-nums">{usd.format(item.amount)}</td>
                {editable && (
                  <td className="py-2 text-right">
                    <form action={removeAction}>
                      {hidden}
                      <input type="hidden" name="itemId" value={item.id} />
                      <button type="submit" disabled={removing} aria-label={`Remove ${item.description}`} className="underline disabled:opacity-60">
                        Remove
                      </button>
                    </form>
                  </td>
                )}
              </tr>
            ))}
          </tbody>
          <tfoot>
            <tr>
              <th scope="row" className="py-2 pr-4 font-medium">Total</th>
              <td className="py-2 pr-4 text-right font-medium tabular-nums">{usd.format(total)}</td>
              {editable && <td />}
            </tr>
          </tfoot>
        </table>
      )}

      {error && (
        <p role="alert" className="mt-4 rounded border border-red-700 px-3 py-2 text-red-800 dark:text-red-300">{error}</p>
      )}

      {editable ? (
        <form action={addAction} className="mt-4 grid gap-4 sm:grid-cols-[1fr_10rem_auto] sm:items-end">
          {hidden}
          <div>
            <label htmlFor="lineItemDescription" className="font-medium">Charge</label>
            <input id="lineItemDescription" name="description" required maxLength={500} defaultValue={added.values?.description} className={input} />
          </div>
          <div>
            <label htmlFor="lineItemAmount" className="font-medium">Amount (USD)</label>
            <input id="lineItemAmount" name="amount" type="number" required min="0.01" max="99999999.99" step="0.01"
              defaultValue={added.values?.amount} className={input} />
          </div>
          <button type="submit" disabled={adding} className="rounded bg-black px-4 py-2 font-medium text-white disabled:opacity-60 dark:bg-white dark:text-black">
            {adding ? "Adding…" : "Add line item"}
          </button>
        </form>
      ) : (
        <p className="mt-4 text-sm opacity-80">Line items can no longer be changed: the bill is past the uploaded step.</p>
      )}
    </section>
  );
}
