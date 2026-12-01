ALTER TABLE "homes" DROP CONSTRAINT "homes_town_tile_key";--> statement-breakpoint
ALTER TABLE "homes" ADD COLUMN "flat" integer DEFAULT 0 NOT NULL;--> statement-breakpoint
ALTER TABLE "homes" ADD CONSTRAINT "homes_town_tile_flat_key" UNIQUE("town_id","x","y","flat");