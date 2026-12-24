import { startTransition, type FormEvent, type ReactNode } from "react";
import { input } from "@/components/styles";
import { STATES } from "@/lib/states";
import type { SavingsSource } from "@/lib/types";

// For <form onSubmit>. Not <form action>: React resets the form after an action, which blanks the selects while
// our state still holds the choice.
export function submitTo(dispatch: (form: FormData) => void) {
  return (event: FormEvent<HTMLFormElement>) => {
    event.preventDefault();
    const form = new FormData(event.currentTarget);
    startTransition(() => dispatch(form));
  };
}

// Parts every savings search shares. Each form shows WillSend above its button, so nobody searches without seeing what leaves.
export function WillSend({ ready, children }: { ready: boolean; children: ReactNode }) {
  return <p className="text-sm text-muted">{ready ? children : "Once you've filled this in, you'll see here exactly what we'll send, and to whom."}</p>;
}

export function StateSelect({ id, value, onChange }: { id: string; value: string; onChange: (state: string) => void }) {
  return (
    <div>
      <label htmlFor={id} className="font-semibold">State</label>
      <select id={id} name="state" required value={value} onChange={(e) => onChange(e.target.value)} className={`${input} [&>option]:bg-paper`}>
        <option value="">Choose a state</option>
        {Object.entries(STATES).map(([code, name]) => <option key={code} value={code}>{name}</option>)}
      </select>
    </div>
  );
}

export function Source({ source }: { source: SavingsSource }) {
  return (
    <p className="mt-4 text-sm text-muted">
      Source: <a href={source.url} rel="noreferrer" className="underline">{source.name}</a>{`, data from ${source.asOf}.`}
    </p>
  );
}
