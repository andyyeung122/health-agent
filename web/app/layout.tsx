import type { Metadata } from "next";
import Link from "next/link";
import { Atkinson_Hyperlegible_Next } from "next/font/google";
import "./globals.css";

const atkinson = Atkinson_Hyperlegible_Next({
  variable: "--font-atkinson",
  subsets: ["latin"],
  fallback: ["Arial", "sans-serif"],
  adjustFontFallback: false, // Next.js has no metrics for this face
});

export const metadata: Metadata = {
  title: "Health Agent",
  description: "Track your medical bills, their progress and your savings.",
};

export default function RootLayout({ children, account }: LayoutProps<"/">) {
  return (
    <html
      lang="en"
      className={`${atkinson.variable} h-full antialiased`}
    >
      <body className="flex min-h-full flex-col bg-paper font-sans text-ink">
        <header className="border-b border-rule">
          <nav aria-label="Main" className="mx-auto flex max-w-6xl flex-wrap items-center gap-x-6 gap-y-2 px-4 py-4">
            <Link href="/" className="font-bold">
              Health Agent
            </Link>
            <Link href="/" className="hover:underline">
              Dashboard
            </Link>
            <Link href="/about" className="hover:underline">
              About
            </Link>
            {account}
          </nav>
        </header>
        <main className="mx-auto w-full max-w-6xl flex-1 px-4 py-8">{children}</main>
      </body>
    </html>
  );
}
