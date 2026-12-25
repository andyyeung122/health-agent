import { NextResponse, type NextRequest } from "next/server";
import { redirectFor } from "@/lib/redirects";

export function proxy(request: NextRequest) {
  const redirect = redirectFor(request.nextUrl.pathname, request.cookies.has("ha_session"));
  if (!redirect) return NextResponse.next();
  const response = NextResponse.redirect(new URL(redirect.to, request.url));
  if (redirect.clearSession) response.cookies.delete("ha_session");
  return response;
}

export const config = {
  matcher: ["/", "/bills/:path*", "/medicines", "/sign-in", "/sign-up", "/session-expired"],
};
