"use client";

import { useActionState, useRef, useState } from "react";
import { Source, submitTo, WillSend } from "@/components/SearchParts";
import { button, errorBox, input } from "@/components/styles";
import type { MedicineResult } from "@/lib/types";

export type MedicineState = { result?: MedicineResult; error?: string };

type Props = {
  csrfToken: string;
  action: (state: MedicineState, form: FormData) => Promise<MedicineState>;
};

export function MedicineSearch({ csrfToken, action }: Props) {
  const [{ result, error }, formAction, pending] = useActionState(action, {});
  const [name, setName] = useState("");
  const field = useRef<HTMLInputElement>(null);

  function choose(choice: string) {
    setName(choice); // fills the field only: the user still sees what will be sent, and presses the button
    field.current?.focus();
  }

  return (
    <>
      <form onSubmit={submitTo(formAction)} className="mt-6 flex max-w-lg flex-col gap-4">
        <input type="hidden" name="csrfToken" value={csrfToken} />
        <div>
          <label htmlFor="medicineName" className="font-semibold">Medicine, strength and form</label>
          <input ref={field} id="medicineName" name="name" required minLength={3} maxLength={200} autoComplete="off" spellCheck={false}
            aria-describedby="medicineHelp" value={name} onChange={(e) => setName(e.target.value)} className={input} />
          <p id="medicineHelp" className="mt-1 text-sm text-muted">Copy it from the package, such as Advil 200 mg tablet.</p>
        </div>
        <WillSend ready={name.trim().length >= 3}>
          We&apos;ll send <strong className="text-ink wrap-anywhere">{name.trim()}</strong> to the National Library of Medicine (rxnav.nlm.nih.gov), then the product
          codes of its generic to Medicaid&apos;s public data site (data.medicaid.gov). Nothing else about you.
        </WillSend>
        <button type="submit" disabled={pending} className={`${button} self-start`}>{pending ? "Searching…" : "Look up medicine"}</button>
      </form>

      {error && <p role="alert" className={`${errorBox} mt-4 max-w-lg`}>{error}</p>}
      {/* Always there, so screen readers announce what appears in it. */}
      <div role="status" className="mt-6">
        {result && !pending && <Result result={result} choose={choose} />}
      </div>
    </>
  );
}

function Result({ result, choose }: { result: MedicineResult; choose: (name: string) => void }) {
  if (result.generic) {
    return (
      <>
        <h2 className="text-xl font-semibold wrap-anywhere">{result.generic}</h2>
        <p className="mt-1">
          {result.brand ? `The generic name for ${result.brand}. ` : "This is the generic name. "}
          Check that it&apos;s what you meant, including the strength.
        </p>
        <p className="mt-2 font-semibold">Ask a pharmacist or doctor before switching.</p>
        <Source source={result.source} />
        <h3 className="mt-8 font-semibold">What pharmacies pay</h3>
        <PharmacyCost cost={result.pharmacyCost} generic={result.generic} />
      </>
    );
  }
  if (result.choices.length > 0) {
    return (
      <>
        <h2 className="text-xl font-semibold">Which one is it?</h2>
        <p className="mt-1">
          {result.brand ? `${result.brand} comes` : "That name comes"} in more than one strength or form. Add yours from the package, or pick its generic here and look it up.
        </p>
        <ul className="mt-4 border-t border-ink">
          {result.choices.map((choice) => (
            <li key={choice} className="border-b border-rule py-2">
              <button type="button" onClick={() => choose(choice)} className="cursor-pointer text-left underline wrap-anywhere">{choice}</button>
            </li>
          ))}
        </ul>
        {result.more && <p className="mt-4">These are the first {result.choices.length}. If yours isn&apos;t here, add its strength and form to the name.</p>}
        <Source source={result.source} />
      </>
    );
  }
  return <p>No medicine found with that name and strength. Check the spelling, and copy the strength from the package. Devices and supplies aren&apos;t listed.</p>;
}

// Whole cents would turn a 3.2 cent tablet into 3.
const unitPrice = (amount: number) =>
  amount.toLocaleString("en-US", { style: "currency", currency: "USD", minimumFractionDigits: 2, maximumFractionDigits: amount < 1 ? 3 : 2 });

function unitName(unit: string | null, generic: string) {
  if (unit === "ML") return "per ml";
  if (unit === "GM") return "per gram";
  return /Tablet$/.test(generic) ? "per tablet" : /Capsule$/.test(generic) ? "per capsule" : "each";
}

function PharmacyCost({ cost, generic }: { cost: MedicineResult["pharmacyCost"]; generic: string }) {
  if (cost?.status === "notFound") return <p className="mt-1">It isn&apos;t on Medicaid&apos;s list of pharmacy costs. It may not be sold as a generic yet. Ask a pharmacist.</p>;
  if (cost?.status !== "ok" || cost.low === null || cost.high === null || !cost.source)
    return <p className="mt-1">Medicaid&apos;s price list isn&apos;t answering right now. Please try again in a minute.</p>;
  const low = unitPrice(cost.low);
  const high = unitPrice(cost.high);
  return (
    <>
      <p className="mt-1 text-2xl font-bold tabular-nums">{`${low === high ? low : `${low} to ${high}`} ${unitName(cost.unit, generic)}`}</p>
      <p className="mt-1">This is what pharmacies pay on average, not the shelf price. Expect to pay more.</p>
      <Source source={cost.source} />
    </>
  );
}
