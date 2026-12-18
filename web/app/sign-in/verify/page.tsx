import type { Metadata } from "next";
import { VerifyCodeForm } from "@/components/VerifyCodeForm";
import { verifyCode } from "@/app/actions/auth";

export const metadata: Metadata = {
  title: "Enter your sign-in code · Health Agent",
};

export default function VerifyPage() {
  return <VerifyCodeForm action={verifyCode} />;
}
