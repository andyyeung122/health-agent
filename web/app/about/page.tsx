import type { Metadata } from "next";

export const metadata: Metadata = {
  title: "How it works · Health Agent",
};

const steps = [
  {
    title: "Upload your bill",
    body: "Take a photo of a medical bill or upload the PDF. You can add as many bills as you like.",
  },
  {
    title: "Savings discovery",
    body: "Every line is reviewed for billing errors, duplicate charges, denied claims and financial-assistance programs you may qualify for.",
  },
  {
    title: "Negotiation",
    body: "An advocate works with the provider and your insurer on your behalf and keeps you updated as the case moves forward.",
  },
  {
    title: "Payment",
    body: "You only pay a share of what you save. If nothing is saved, you pay nothing.",
  },
];

// No data fetching: Next.js prerenders this page once at build time.
export default function AboutPage() {
  return (
    <section aria-labelledby="how-it-works">
      <h1 id="how-it-works" className="text-3xl font-semibold">
        How it works
      </h1>
      <ol className="mt-8 grid gap-6 sm:grid-cols-2">
        {steps.map((step, i) => (
          <li key={step.title} className="rounded-lg border border-black/10 p-6 dark:border-white/15">
            <p className="text-sm font-medium opacity-70">Step {i + 1}</p>
            <h2 className="mt-1 text-xl font-semibold">{step.title}</h2>
            <p className="mt-2 leading-relaxed">{step.body}</p>
          </li>
        ))}
      </ol>
    </section>
  );
}
