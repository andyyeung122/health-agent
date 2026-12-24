"use client";

import { useActionState, useState } from "react";
import { Source, StateSelect, submitTo, WillSend } from "@/components/SearchParts";
import { button, errorBox, input } from "@/components/styles";
import { STATES } from "@/lib/states";
import type { HospitalResult } from "@/lib/types";

export type HospitalState = { result?: HospitalResult; error?: string };

type Props = {
  providerName: string;
  csrfToken: string;
  action: (state: HospitalState, form: FormData) => Promise<HospitalState>;
};

export function HospitalSearch({ providerName, csrfToken, action }: Props) {
  const [{ result, error }, formAction, pending] = useActionState(action, {});
  const [name, setName] = useState(providerName.slice(0, 100));
  const [state, setState] = useState("");

  return (
    <section aria-labelledby="hospital-help" className="mt-10">
      <h2 id="hospital-help" className="text-xl font-semibold">Can the hospital help with the cost?</h2>
      <p className="mt-1">Nonprofit hospitals must have a financial assistance policy. See whether yours is one.</p>

      <form onSubmit={submitTo(formAction)} className="mt-4 flex max-w-lg flex-col gap-4">
        <input type="hidden" name="csrfToken" value={csrfToken} />
        <div>
          <label htmlFor="hospitalName" className="font-semibold">Hospital name, or part of it</label>
          <input id="hospitalName" name="name" required minLength={3} maxLength={100} value={name} onChange={(e) => setName(e.target.value)} className={input} />
        </div>
        <StateSelect id="hospitalState" value={state} onChange={setState} />
        <WillSend ready={name.trim().length >= 3 && state !== ""}>
          We&apos;ll send <strong className="text-ink">{name.trim()}</strong> and <strong className="text-ink">{STATES[state]}</strong> to
          Medicare&apos;s public data site (data.cms.gov). Nothing else about you or your bill.
        </WillSend>
        <button type="submit" disabled={pending} className={`${button} self-start`}>{pending ? "Searching…" : "Search hospitals"}</button>
      </form>

      {error && <p role="alert" className={`${errorBox} mt-4 max-w-lg`}>{error}</p>}
      {/* Always there, so screen readers announce what appears in it. */}
      <div role="status" className="mt-6">
        {result && !pending && (result.hospitals.length === 0 ? (
          <p>No hospital found with that name in that state. Try fewer words, such as only the first. A clinic or doctor&apos;s office won&apos;t be listed.</p>
        ) : (
          <>
            <ul className="border-t border-ink">
              {result.hospitals.map((h, i) => (
                <li key={i} className="border-b border-rule py-4">
                  <p className="font-semibold wrap-anywhere">{h.name}</p>
                  <p className="text-muted">{h.phone ? `${h.city} · ${h.phone}` : h.city}</p>
                  <p className={`mt-1 ${h.nonprofit ? "text-saved" : ""}`}>
                    {h.nonprofit
                      ? "Nonprofit. Federal law requires this hospital to have a written financial assistance policy. Ask the billing office for it."
                      : "Not listed as a nonprofit. It may still offer help. Ask the billing office."}
                  </p>
                </li>
              ))}
            </ul>
            {result.more && <p className="mt-4">These are the first {result.hospitals.length}. Type more of the name to narrow it down.</p>}
            <Source source={result.source} />
          </>
        ))}
      </div>
    </section>
  );
}
