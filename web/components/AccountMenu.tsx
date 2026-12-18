type Props = {
  email: string;
  csrfToken: string;
  signOut: (form: FormData) => Promise<void>;
};

// The CSRF token rides along as a hidden field; the signOut action sends it as X-CSRF-Token.
export function AccountMenu({ email, csrfToken, signOut }: Props) {
  return (
    <form action={signOut} className="ml-auto flex items-center gap-4">
      <span className="text-sm opacity-80">{email}</span>
      <input type="hidden" name="csrfToken" value={csrfToken} />
      <button type="submit" className="underline">Sign out</button>
    </form>
  );
}
