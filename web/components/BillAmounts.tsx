import { usd } from "@/components/BillTable";
import type { BillStatus } from "@/lib/types";

type Props = { billed: number; saved: number | null; status: BillStatus };

// What the bill stands at now. Changes amount, colour and wording once savings are applied.
export function BillAmounts({ billed, saved, status }: Props) {
  const applied = saved !== null && saved > 0;
  // Whole cents, so the result never shows floating-point noise.
  const now = usd.format((Math.round(billed * 100) - Math.round((saved ?? 0) * 100)) / 100);
  const none = status === "resolved" ? "No savings found" : "No savings applied yet";

  return (
    <div className="mt-8">
      {/* Struck-out text isn't announced, so screen readers get one sentence instead of the pieces. */}
      <p className="sr-only">
        {applied ? `Now ${now}. Billed ${usd.format(billed)}, savings applied ${usd.format(saved)}.` : `Now ${now}. ${none}.`}
      </p>
      <div aria-hidden="true">
        <p className="font-semibold">Now</p>
        <p className={`text-5xl font-[750] tabular-nums ${applied ? "text-saved" : ""}`}>{now}</p>
        {applied ? (
          <div className="mt-3 flex flex-wrap gap-x-6 gap-y-1 text-xl tabular-nums">
            <p>Billed <s className="text-correction decoration-2">{usd.format(billed)}</s></p>
            <p className="font-semibold text-saved">{`Savings applied: −${usd.format(saved)}`}</p>
          </div>
        ) : (
          <p className="mt-3 text-muted">{none}</p>
        )}
      </div>
    </div>
  );
}
