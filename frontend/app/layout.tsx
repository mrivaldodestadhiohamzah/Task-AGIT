import type { Metadata } from 'next';
import './globals.css';

export const metadata: Metadata = {
  title: 'Access Request Hub',
  description: 'Local access request and approval workspace',
};

export default function RootLayout({ children }: Readonly<{ children: React.ReactNode }>) {
  return <html lang="en"><body>{children}</body></html>;
}
