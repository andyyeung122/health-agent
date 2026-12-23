import Link from "next/link";
import { button } from "@/components/styles";

// Also what a missing bill shows, and someone else's: the wording must not tell them apart.
export default function NotFound() {
  return (
    <div>
      <h1 className="text-3xl font-bold">We can&apos;t find that page</h1>
      <p className="mt-2 text-muted">The address may be wrong, or the page may not exist any more.</p>
      <Link href="/" className={`${button} mt-6`}>Go to your bills</Link>
    </div>
  );
}
