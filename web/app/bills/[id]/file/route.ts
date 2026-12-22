import { redirect } from "next/navigation";
import { bffFetch } from "@/lib/bff";

// Streams the file from the BFF, which checks that it's mine. Only the headers a download needs are passed on.
export async function GET(_request: Request, { params }: RouteContext<"/bills/[id]/file">) {
  const { id } = await params;
  // notFound() would only set the status (the browser then shows its own error); the bill's page shows ours.
  const missing = `/bills/${encodeURIComponent(id)}`;
  if (!/^\d{1,9}$/.test(id)) redirect(missing);
  const res = await bffFetch(`/api/bills/${id}/file`);
  if (res.status === 401) redirect("/session-expired");
  if (res.status === 404) redirect(missing);
  if (!res.ok) throw new Error(`HealthPortal responded ${res.status}`);

  const headers = new Headers({ "X-Content-Type-Options": "nosniff", "Cache-Control": "private, no-store" });
  for (const name of ["Content-Type", "Content-Length", "Content-Disposition"]) {
    const value = res.headers.get(name);
    if (value) headers.set(name, value);
  }
  return new Response(res.body, { headers });
}
