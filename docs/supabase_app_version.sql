-- Tall Crawl: Remote App Version Check (Supabase)
-- Run this once in your Supabase SQL Editor.

create table if not exists public.app_versions (
  platform text primary key,
  latest_version text not null,
  store_url text,
  release_notes text,
  updated_at timestamptz not null default now()
);

alter table public.app_versions enable row level security;

drop policy if exists "Allow public read app_versions" on public.app_versions;
create policy "Allow public read app_versions"
  on public.app_versions
  for select
  using (true);

create or replace function public.get_app_version(p_platform text default 'android')
returns table (
  latest_version text,
  store_url text,
  release_notes text
)
language sql
stable
security definer
as $$
  select latest_version, store_url, release_notes
  from public.app_versions
  where platform = lower(coalesce(p_platform, 'android'))
  limit 1;
$$;

grant execute on function public.get_app_version(text) to anon, authenticated;

-- Seed initial rows (update latest_version whenever you publish a new build):
insert into public.app_versions (platform, latest_version, store_url, release_notes)
values
  ('android', '1.0.0', 'https://play.google.com/store/apps/details?id=com.sillycon.tallcrawl&hl=en', 'A new version of Tall Crawl is ready with new and improved features!'),
  ('ios',     '1.0.0', 'https://apps.apple.com/app/id0000000000',                                     'A new version of Tall Crawl is ready with new and improved features!')
on conflict (platform) do update set
  store_url = excluded.store_url,
  release_notes = excluded.release_notes;
