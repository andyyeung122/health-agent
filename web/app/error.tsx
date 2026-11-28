"use client"; // Error boundaries must be Client Components

import { useEffect } from "react";

export default function Error({ error, retry }: { error: unknown; retry: () => void }) {
  useEffect(() => {
    console.error(error);
  }, [error]);

  return (
    <div role="alert">
      <h1 className="text-2xl font-semibold">We couldn&apos;t load your bills</h1>
      <p className="mt-2">The service is unavailable right now. Please try again in a moment.</p>
      <button
        type="button"
        onClick={() => retry()}
        className="mt-4 rounded-md border border-black/20 px-4 py-2 hover:bg-black/5 dark:border-white/25 dark:hover:bg-white/10"
      >
        Try again
      </button>
    </div>
  );
}
