import type { NextConfig } from "next";

const nextConfig: NextConfig = {
  // Self-contained server in .next/standalone, used by web/Dockerfile.
  output: "standalone",
  cacheComponents: true,
  partialPrefetching: true,
  experimental: {
    // Bill uploads: a 10 MB file plus the form around it. The proxy limit matters most: over it,
    // the body is cut short silently instead of refused.
    serverActions: { bodySizeLimit: "11mb" },
    proxyClientMaxBodySize: "11mb",
  },
  turbopack: {
    rules: {
      "*.css": {
        loaders: ["@tailwindcss/turbopack"],
        as: "*.css",
      },
    },
  },
};

export default nextConfig;
