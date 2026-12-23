import { afterEach, describe, expect, it } from "vitest";
import { cleanup, render, screen, within } from "@testing-library/react";
import { BillTable } from "./BillTable";
import type { Bill, BillStatus } from "@/lib/types";

// A US time zone: a naive `new Date("2026-11-05")` would show Nov 4 here.
process.env.TZ = "America/New_York";

afterEach(cleanup);

const bill = (overrides: Partial<Bill> = {}): Bill => ({
  id: 1,
  providerName: "Northgate Imaging",
  description: "MRI, left knee",
  serviceDate: "2026-11-05",
  billedAmount: 1840,
  savedAmount: 612.5,
  status: "negotiating",
  ...overrides,
});

describe("BillTable", () => {
  it("renders one row per bill with provider, description, date and billed amount", () => {
    render(<BillTable bills={[bill(), bill({ id: 2, providerName: "Summit Urgent Care" })]} />);

    const rows = screen.getAllByRole("row").slice(1); // skip the header row
    expect(rows).toHaveLength(2);
    const first = within(rows[0]);
    expect(first.getByText("Northgate Imaging")).toBeTruthy();
    expect(first.getByText("MRI, left knee")).toBeTruthy();
    expect(first.getByText("Nov 5, 2026")).toBeTruthy();
    expect(first.getByText("$1,840.00")).toBeTruthy();
  });

  it("shows savings as USD, or a dash when none found yet", () => {
    render(<BillTable bills={[bill(), bill({ id: 2, savedAmount: null })]} />);

    const [withSavings, without] = screen.getAllByRole("row").slice(1);
    expect(within(withSavings).getByText("$612.50")).toBeTruthy();
    expect(within(without).getByText("—")).toBeTruthy();
  });

  it.each<[BillStatus, string]>([
    ["uploaded", "Step 1 of 4: Uploaded"],
    ["reviewing", "Step 2 of 4: Reviewing"],
    ["negotiating", "Step 3 of 4: Negotiating"],
    ["resolved", "Step 4 of 4: Resolved"],
  ])("shows progress for status %s as text, not colour alone", (status, label) => {
    render(<BillTable bills={[bill({ status })]} />);

    expect(screen.getByText(label)).toBeTruthy();
  });

  // Restyled as blocks on phones, which can drop the elements' own roles; jsdom can't show that, so check the attributes.
  it("states its table roles explicitly", () => {
    const { container } = render(<BillTable bills={[bill()]} />);

    const roles = { table: "table", thead: "rowgroup", tbody: "rowgroup", tr: "row", th: "columnheader", td: "cell" };
    for (const [tag, role] of Object.entries(roles))
      for (const el of container.querySelectorAll(tag)) expect(el.getAttribute("role"), tag).toBe(role);
  });

  it("links each provider name to its bill", () => {
    render(<BillTable bills={[bill({ id: 7 }), bill({ id: 9, providerName: "Summit Urgent Care" })]} />);

    expect(screen.getByRole("link", { name: "Northgate Imaging" }).getAttribute("href")).toBe("/bills/7");
    expect(screen.getByRole("link", { name: "Summit Urgent Care" }).getAttribute("href")).toBe("/bills/9");
  });

  it("says so when there are no bills", () => {
    render(<BillTable bills={[]} />);

    expect(screen.getByText("No bills yet.")).toBeTruthy();
    expect(screen.getByRole("link", { name: "Upload your first bill" }).getAttribute("href")).toBe("/bills/new");
    expect(screen.queryByRole("table")).toBeNull();
  });
});
