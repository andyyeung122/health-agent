import Link from "next/link";

type Props = {
  email: string;
  csrfToken: string;
  signOut: (form: FormData) => Promise<void>;
};

// The CSRF token rides along as a hidden field; the signOut action sends it as X-CSRF-Token.
export function AccountMenu({ email, csrfToken, signOut }: Props) {
  return (
    <>
      <Link href="/medicines" className="hover:underline">Medicines</Link>
      <form action={signOut} className="flex min-w-0 max-w-full items-center gap-4 sm:ml-auto">
        <span className="truncate text-sm text-muted">{email}</span>
        <input type="hidden" name="csrfToken" value={csrfToken} />
        <button type="submit" className="shrink-0 cursor-pointer underline">Sign out</button>
      </form>
    </>
  );
}
