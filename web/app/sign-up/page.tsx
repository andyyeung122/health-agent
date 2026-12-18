import type { Metadata } from "next";
import { AuthForm } from "@/components/AuthForm";
import { signUp } from "@/app/actions/auth";

export const metadata: Metadata = {
  title: "Create your account · Health Agent",
};

export default function SignUpPage() {
  return <AuthForm mode="sign-up" action={signUp} />;
}
