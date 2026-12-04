import { defineConfig } from 'orval'

// openapi/scheduler.json is written by `dotnet build` of the backend.
// From it we generate one module of Zod schemas; TypeScript types are inferred from those.
export default defineConfig({
  scheduler: {
    input: './openapi/scheduler.json',
    output: {
      schemas: { path: './src/api/generated/schemas.zod.ts', type: 'zod', mode: 'single' },
      clean: ['./src/api/generated'],
    },
  },
})
