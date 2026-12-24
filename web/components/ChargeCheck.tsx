"use client";

import { useActionState, useState } from "react";
import { usd } from "@/components/BillTable";
import { Source, StateSelect, submitTo, WillSend } from "@/components/SearchParts";
import { button, errorBox, input } from "@/components/styles";
import { STATES } from "@/lib/states";
import type { ChargeResult, LineItem } from "@/lib/types";

export type ChargeState = { result?: ChargeResult; error?: string; searched?: { code: string; state: string; setting: string } };

type Props = {
  items: LineItem[];
  csrfToken: string;
  action: (state: ChargeState, form: FormData) => Promise<ChargeState>;
};

export function ChargeCheck({ items, csrfToken, action }: Props) {
  const [{ result, error, searched }, formAction, pending] = useActionState(action, {});
  const [item, setItem] = useState(items.length > 0 ? String(items[0].id) : "");
  const [typed, setTyped] = useState("");
  const [code, setCode] = useState("");
  const [state, setState] = useState("");
  const [setting, setSetting] = useState("");
  const amount = items.find((i) => String(i.id) === item)?.amount ?? Number(typed);

  return (
    <section aria-labelledby="charge-check" className="mt-12">
      <h2 id="charge-check" className="text-xl font-semibold">Is a charge high?</h2>
      <p className="mt-1">Compare one charge with what Medicare allows for the same service.</p>

      <form onSubmit={submitTo(formAction)} className="mt-4 flex max-w-lg flex-col gap-4">
        <input type="hidden" name="csrfToken" value={csrfToken} />
        {/* The charge and the amount have no `name`: they stay in the browser and are never sent anywhere. */}
        {items.length > 0 && (
          <div>
            <label htmlFor="chargeItem" className="font-semibold">Which charge?</label>
            <select id="chargeItem" value={item} onChange={(e) => setItem(e.target.value)} className={`${input} [&>option]:bg-paper`}>
              {items.map((i) => <option key={i.id} value={i.id}>{`${i.description}, ${usd.format(i.amount)}`}</option>)}
              <option value="">Another amount</option>
            </select>
          </div>
        )}
        {item === "" && (
          <div>
            <label htmlFor="chargeAmount" className="font-semibold">What you were charged (USD)</label>
            <input id="chargeAmount" type="number" required min="0.01" max="99999999.99" step="0.01" value={typed} onChange={(e) => setTyped(e.target.value)} className={input} />
          </div>
        )}
        <div>
          <label htmlFor="chargeCode" className="font-semibold">Procedure code</label>
          <input id="chargeCode" name="code" required maxLength={7} autoComplete="off" spellCheck={false} aria-describedby="chargeCodeHelp"
            value={code} onChange={(e) => setCode(e.target.value)} className={`${input} uppercase tabular-nums`} />
          <p id="chargeCodeHelp" className="mt-1 text-sm text-muted">
            A 5-character code on an itemized bill, often labelled CPT or HCPCS. If yours has none, ask the provider for an itemized bill.
          </p>
        </div>
        <StateSelect id="chargeState" value={state} onChange={setState} />
        <fieldset>
          <legend className="font-semibold">Where was the care given?</legend>
          {[["office", "Doctor's office or clinic"], ["facility", "Hospital"]].map(([value, label]) => (
            <label key={value} className="mt-1 flex items-center gap-2">
              <input type="radio" name="setting" value={value} required checked={setting === value} onChange={() => setSetting(value)} className="size-4 accent-ink" />
              {label}
            </label>
          ))}
        </fieldset>
        <WillSend ready={code.trim().length === 5}>
          We&apos;ll send only the code <strong className="text-ink">{code.trim().toUpperCase()}</strong> to Medicare&apos;s public data site (data.cms.gov).
          Your state and your charge stay with us.
        </WillSend>
        <button type="submit" disabled={pending} className={`${button} self-start`}>{pending ? "Checking…" : "Check this charge"}</button>
      </form>

      {error && <p role="alert" className={`${errorBox} mt-4 max-w-lg`}>{error}</p>}
      <div role="status" className="mt-6">
        {result && searched && !pending && (!result.state && !result.national ? (
          <p>
            {`Medicare has no figures for code ${searched.code} ${searched.setting === "facility" ? "in a hospital" : "in an office or clinic"}. `}
            Check the code, or try the other place of care.
          </p>
        ) : (
          <>
            <h3 className="font-semibold">{`Code ${searched.code}, ${searched.setting === "facility" ? "in a hospital" : "in an office or clinic"}`}</h3>
            {result.description && <p className="text-muted">{result.description}</p>}
            <table className="mt-2 w-full border-collapse text-left">
              <thead>
                <tr className="border-b border-ink text-sm">
                  <th scope="col" className="py-2 pr-4 font-semibold">Average for one service</th>
                  {result.state && <th scope="col" className="py-2 pr-4 text-right font-semibold">{STATES[searched.state]}</th>}
                  {result.national && <th scope="col" className="py-2 text-right font-semibold">United States</th>}
                </tr>
              </thead>
              <tbody>
                {([["Medicare allows", "medicareAllowed"], ["Providers charge", "averageCharge"]] as const).map(([label, key]) => (
                  <tr key={key} className="border-b border-rule">
                    <th scope="row" className="py-2 pr-4 font-normal">{label}</th>
                    {result.state && <td className="py-2 pr-4 text-right tabular-nums">{usd.format(result.state[key])}</td>}
                    {result.national && <td className="py-2 text-right tabular-nums">{usd.format(result.national[key])}</td>}
                  </tr>
                ))}
              </tbody>
            </table>
            {amount > 0 && <p className="mt-4 font-semibold">{`You were charged ${usd.format(amount)}.`}</p>}
            {!result.state && <p className="mt-2">{`Medicare has no figures for ${STATES[searched.state]}, so these are for the whole country.`}</p>}
            {searched.setting === "facility" && (
              <p className="mt-2 font-semibold">These figures cover only the doctor&apos;s part. The hospital&apos;s own fee is extra and isn&apos;t included.</p>
            )}
            <p className="mt-2">Medicare&apos;s amount isn&apos;t what you owe. It&apos;s a reference you can use when you ask for a lower price.</p>
            <Source source={result.source} />
          </>
        ))}
      </div>
    </section>
  );
}
