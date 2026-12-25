import type { NextConfig } from "next";

const nextConfig: NextConfig = {
  experimental: {
    useTypeScriptCli: false,
  },
  async rewrites() {
    const backendApiUrl = process.env.BACKEND_API_URL ?? "http://localhost:5000";
    return [{
      source: "/api/v1/:path*",
      destination: `${backendApiUrl.replace(/\/+$/, "")}/api/v1/:path*`,
    }];
  },
};

export default nextConfig;
