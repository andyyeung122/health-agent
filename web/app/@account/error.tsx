"use client"; // Error boundaries must be Client Components

// The page's own error message is enough; without this, app/error.tsx would show a second one in the header.
export default function NoAccountMenuOnError() {
  return null;
}
