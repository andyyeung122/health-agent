"use client";

import { useActionState, useRef } from "react";
import { usd } from "@/components/BillTable";
import { button, errorBox, input } from "@/components/styles";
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
    <section aria-labelledby="line-items" className="mt-10">
      <h2 id="line-items" ref={heading} tabIndex={-1} className="text-xl font-semibold">Line items</h2>

      {items.length === 0 ? (
        <p className="mt-2">No line items yet.</p>
      ) : (
        <table className="mt-2 w-full border-collapse text-left">
          <thead>
            <tr className="border-b border-ink text-sm">
              <th scope="col" className="py-2 pr-4 font-semibold">Charge</th>
              <th scope="col" className={`py-2 text-right font-semibold ${editable ? "pr-6" : ""}`}>Amount</th>
              {editable && <th scope="col" className="py-2"><span className="sr-only">Actions</span></th>}
            </tr>
          </thead>
          <tbody>
            {items.map((item) => (
              <tr key={item.id} className="border-b border-rule">
                <td className="py-2 pr-4 wrap-anywhere">{item.description}</td>
                <td className={`py-2 text-right tabular-nums ${editable ? "pr-6" : ""}`}>{usd.format(item.amount)}</td>
                {editable && (
                  <td className="py-2 text-right">
                    <form action={removeAction}>
                      {hidden}
                      <input type="hidden" name="itemId" value={item.id} />
                      <button type="submit" disabled={removing} aria-label={`Remove ${item.description}`} className="cursor-pointer underline disabled:opacity-60">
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
              <th scope="row" className="py-2 pr-4 font-semibold">Total</th>
              <td className={`py-2 text-right font-semibold tabular-nums ${editable ? "pr-6" : ""}`}>{usd.format(total)}</td>
              {editable && <td />}
            </tr>
          </tfoot>
        </table>
      )}

      {error && (
        <p role="alert" className={`${errorBox} mt-4`}>{error}</p>
      )}

      {editable ? (
        <form action={addAction} className="mt-4 grid gap-4 sm:grid-cols-[1fr_10rem_auto] sm:items-end">
          {hidden}
          <div>
            <label htmlFor="lineItemDescription" className="font-semibold">Charge</label>
            <input id="lineItemDescription" name="description" required maxLength={500} defaultValue={added.values?.description} className={input} />
          </div>
          <div>
            <label htmlFor="lineItemAmount" className="font-semibold">Amount (USD)</label>
            <input id="lineItemAmount" name="amount" type="number" required min="0.01" max="99999999.99" step="0.01"
              defaultValue={added.values?.amount} className={input} />
          </div>
          <button type="submit" disabled={adding} className={button}>
            {adding ? "Adding…" : "Add line item"}
          </button>
        </form>
      ) : (
        <p className="mt-4 text-sm text-muted">Line items can no longer be changed: the bill is past the uploaded step.</p>
      )}
    </section>
  );
}
