"use client";

import { useActionState, useState, type FormEvent } from "react";

export type UploadValues = { providerName: string; description: string; serviceDate: string; billedAmount: string };
export type UploadState = { error?: string; values?: UploadValues };

type Props = {
  action: (state: UploadState, form: FormData) => Promise<UploadState>;
  csrfToken: string;
};

// WebAPI is the authority on every rule; this check only exists because Next.js refuses a bigger body
// before the action runs, which would show the error page instead of this form.
const MAX_FILE_BYTES = 10 * 1024 * 1024;

const input = "mt-1 w-full rounded border border-black/20 px-3 py-2 dark:border-white/25 dark:bg-transparent";

export function UploadBillForm({ action, csrfToken }: Props) {
  const [state, formAction, pending] = useActionState(action, {});
  const [tooBig, setTooBig] = useState(false);
  const error = tooBig ? "This file is larger than 10 MB. Choose a smaller file." : state.error;
  const values = state.values;

  function checkSize(event: FormEvent<HTMLFormElement>) {
    const file = (event.currentTarget.elements.namedItem("file") as HTMLInputElement).files?.[0];
    const over = (file?.size ?? 0) > MAX_FILE_BYTES;
    setTooBig(over);
    if (over) event.preventDefault(); // the action doesn't run, so nothing is reset
  }

  return (
    <form action={formAction} onSubmit={checkSize} className="flex max-w-lg flex-col gap-4">
      <input type="hidden" name="csrfToken" value={csrfToken} />

      <div>
        <label htmlFor="providerName" className="font-medium">Provider</label>
        <input id="providerName" name="providerName" required maxLength={200} defaultValue={values?.providerName} className={input} />
      </div>

      <div>
        <label htmlFor="description" className="font-medium">What the bill is for</label>
        <input id="description" name="description" required maxLength={500} defaultValue={values?.description} className={input} />
      </div>

      <div>
        <label htmlFor="serviceDate" className="font-medium">Date of service</label>
        <input id="serviceDate" name="serviceDate" type="date" required defaultValue={values?.serviceDate} className={input} />
      </div>

      <div>
        <label htmlFor="billedAmount" className="font-medium">Amount billed (USD)</label>
        <input id="billedAmount" name="billedAmount" type="number" required min="0.01" max="99999999.99" step="0.01"
          defaultValue={values?.billedAmount} className={input} />
      </div>

      <div>
        {/* Browsers never refill a file field, so after an error the file is chosen again. */}
        <label htmlFor="file" className="font-medium">Bill (PDF, JPEG or PNG, up to 10 MB)</label>
        <input id="file" name="file" type="file" required accept="application/pdf,image/jpeg,image/png" className="mt-1 block w-full" />
      </div>

      {error && (
        <p role="alert" className="rounded border border-red-700 px-3 py-2 text-red-800 dark:text-red-300">
          {error}
        </p>
      )}

      <button
        type="submit"
        disabled={pending}
        className="self-start rounded bg-black px-4 py-2 font-medium text-white disabled:opacity-60 dark:bg-white dark:text-black"
      >
        {pending ? "Uploading…" : "Upload bill"}
      </button>
    </form>
  );
}
