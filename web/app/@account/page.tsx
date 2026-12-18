import { Suspense } from "react";
import { AccountMenu } from "@/components/AccountMenu";
import { signOut } from "@/app/actions/auth";
import { getUser } from "@/lib/session";

// The header's account area for "/". Other routes get default.tsx, so they stay fully static.
export default function Account() {
  return (
    <Suspense fallback={null}>
      <SignedInAs />
    </Suspense>
  );
}

async function SignedInAs() {
  const user = await getUser();
  return user && <AccountMenu email={user.email} csrfToken={user.csrfToken} signOut={signOut} />;
}
