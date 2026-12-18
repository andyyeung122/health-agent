import type { Metadata } from "next";
import { AuthForm } from "@/components/AuthForm";
import { signIn } from "@/app/actions/auth";

export const metadata: Metadata = {
  title: "Sign in · Health Agent",
};

export default function SignInPage() {
  return <AuthForm mode="sign-in" action={signIn} />;
}
