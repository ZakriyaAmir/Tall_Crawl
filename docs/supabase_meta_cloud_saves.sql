-- Meta Quest Cloud Save table & RPCs for Tall Crawl (project ref xghagpymnkrehqhlggvc).
-- Meta Horizon Platform SDK v210 removed CloudStorage2; this provides real per-Meta-account
-- cloud save upload/download using the same Supabase project and publishable key as leaderboards.
--
-- How to apply:
--   1. Open Supabase Dashboard -> SQL Editor -> New query
--   2. Paste this entire file and click Run.
--
-- Security note:
--   The table lives in the non-exposed schema leaderboard_private with RLS enabled and no direct grants.
--   Clients can only call public.meta_save_put / public.meta_save_get with the publishable key.
--   For stronger anti-tamper protection later, gate writes behind a Supabase Edge Function that verifies
--   Oculus Users.GetUserProof() against Meta's Graph API.

create schema if not exists leaderboard_private;
revoke all on schema leaderboard_private from public, anon, authenticated;

create table if not exists leaderboard_private.meta_cloud_saves (
  game text not null check (game in ('tall_crawl')),
  meta_user_id text not null check (meta_user_id ~ '^[0-9]{1,32}$'),
  payload_json text not null check (char_length(payload_json) between 2 and 262144),
  saved_at_ms bigint not null default 0 check (saved_at_ms >= 0),
  updated_at timestamptz not null default now(),
  primary key (game, meta_user_id)
);

alter table leaderboard_private.meta_cloud_saves enable row level security;
revoke all on leaderboard_private.meta_cloud_saves from public, anon, authenticated;

create or replace function public.meta_save_put(
  p_game text,
  p_meta_user_id text,
  p_payload_json text,
  p_saved_at_ms bigint
)
returns jsonb
language plpgsql
security definer
set search_path = leaderboard_private, pg_temp
as $$
begin
  if p_game is distinct from 'tall_crawl' then
    raise exception 'Unsupported game' using errcode = '22023';
  end if;
  if p_meta_user_id is null or p_meta_user_id !~ '^[0-9]{1,32}$' then
    raise exception 'Invalid meta_user_id' using errcode = '22023';
  end if;
  if p_payload_json is null or char_length(p_payload_json) < 2 or char_length(p_payload_json) > 262144 then
    raise exception 'Invalid payload_json' using errcode = '22023';
  end if;
  if p_saved_at_ms is null or p_saved_at_ms < 0 then
    raise exception 'Invalid saved_at_ms' using errcode = '22023';
  end if;

  insert into leaderboard_private.meta_cloud_saves (game, meta_user_id, payload_json, saved_at_ms, updated_at)
  values (p_game, p_meta_user_id, p_payload_json, p_saved_at_ms, now())
  on conflict (game, meta_user_id) do update
  set payload_json = excluded.payload_json,
      saved_at_ms = excluded.saved_at_ms,
      updated_at = now();

  return jsonb_build_object('ok', true, 'saved_at_ms', p_saved_at_ms);
end;
$$;

create or replace function public.meta_save_get(
  p_game text,
  p_meta_user_id text
)
returns jsonb
language plpgsql
security definer
set search_path = leaderboard_private, pg_temp
as $$
declare
  v_row leaderboard_private.meta_cloud_saves%rowtype;
begin
  if p_game is distinct from 'tall_crawl' then
    raise exception 'Unsupported game' using errcode = '22023';
  end if;
  if p_meta_user_id is null or p_meta_user_id !~ '^[0-9]{1,32}$' then
    raise exception 'Invalid meta_user_id' using errcode = '22023';
  end if;

  select * into v_row
  from leaderboard_private.meta_cloud_saves
  where game = p_game and meta_user_id = p_meta_user_id;

  if not found then
    return jsonb_build_object('found', false);
  end if;

  return jsonb_build_object(
    'found', true,
    'payload_json', v_row.payload_json,
    'saved_at_ms', v_row.saved_at_ms
  );
end;
$$;

revoke all on function public.meta_save_put(text, text, text, bigint) from public;
revoke all on function public.meta_save_get(text, text) from public;
grant execute on function public.meta_save_put(text, text, text, bigint) to anon, authenticated;
grant execute on function public.meta_save_get(text, text) to anon, authenticated;
