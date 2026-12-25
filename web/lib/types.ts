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

// POST /api/savings/...: public data, with where it comes from and how old it is.
export type SavingsSource = { name: string; url: string; asOf: string };
export type HospitalResult = {
  hospitals: { name: string; city: string; phone: string | null; nonprofit: boolean }[];
  more: boolean;
  source: SavingsSource;
};
export type ChargeFigures = { averageCharge: number; medicareAllowed: number };
export type ChargeResult = { state: ChargeFigures | null; national: ChargeFigures | null; description: string | null; source: SavingsSource };
// One product matched: generic and pharmacyCost. Several: choices. None: neither.
export type MedicineResult = {
  brand: string | null;
  generic: string | null;
  choices: string[];
  more: boolean;
  source: SavingsSource;
  pharmacyCost: { status: "ok" | "notFound" | "unavailable"; low: number | null; high: number | null; unit: string | null; source: SavingsSource | null } | null;
};
