"use client"; // Error boundaries must be Client Components

import { useEffect } from "react";
import { button } from "@/components/styles";

export default function Error({ error, retry }: { error: unknown; retry: () => void }) {
  useEffect(() => {
    console.error(error);
  }, [error]);

  return (
    <div role="alert">
      <h1 className="text-2xl font-bold">We couldn&apos;t load your bills</h1>
      <p className="mt-2">The service is unavailable right now. Please try again in a moment.</p>
      <button
        type="button"
        onClick={() => retry()}
        className={`${button} mt-4`}
      >
        Try again
      </button>
    </div>
  );
}
