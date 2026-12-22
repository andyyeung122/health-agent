// Matches the JSON from HealthPortal's GET /api/bills.
export type BillStatus = "uploaded" | "reviewing" | "negotiating" | "resolved";

export type Bill = {
  id: number;
  providerName: string;
  description: string;
  serviceDate: string; // "YYYY-MM-DD"
  billedAmount: number;
  savedAmount: number | null;
  status: BillStatus;
};

export type LineItem = { id: number; description: string; amount: number };

// GET /api/bills/{id}: the bill and its line items.
export type BillDetail = Bill & { lineItems: LineItem[]; demoControls: boolean };
