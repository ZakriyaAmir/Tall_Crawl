-- Supabase leaderboards for Tall Crawl + WordWise Solitaire (project ref xghagpymnkrehqhlggvc).
-- Reference copy of the migrations applied with the Supabase MCP, in order:
--   1. game_leaderboards  2. leaderboard_name_no_markup  3. leaderboard_return_player_id  4. leaderboard_avatar_url
-- No secrets here. Clients use only the project URL + publishable (anon) key and call public.lb_* RPCs.
-- Tables live in the non-exposed schema leaderboard_private with RLS enabled and no policies / grants;
-- only SECURITY DEFINER functions (which check sha256(secret) per player) can touch them.

-- ===== 1. game_leaderboards =====
-- Game leaderboards for Sillycon games (Tall Crawl, WordWise Solitaire).
-- Ownership: each install generates a random player_id (uuid) + a 256-bit secret. Only sha256(secret) is stored.
-- Tables live in a schema that the Data API does not expose; clients can only use the public lb_* RPCs.
create schema if not exists leaderboard_private;
revoke all on schema leaderboard_private from public, anon, authenticated;

create table leaderboard_private.players (
  game text not null check (game in ('tall_crawl', 'wordwise_solitaire')),
  player_id uuid not null,
  secret_hash bytea not null,
  display_name text not null check (char_length(display_name) between 1 and 16 and display_name !~ '[[:cntrl:]]'),
  constraint players_display_name_no_markup check (display_name !~ '[<>]'),
  country_code text check (country_code ~ '^[A-Z]{2}$'),
  all_time_score bigint not null default 0 check (all_time_score >= 0),
  all_time_at timestamptz not null default now(),
  created_at timestamptz not null default now(),
  updated_at timestamptz not null default now(),
  primary key (game, player_id)
);

create table leaderboard_private.period_scores (
  game text not null,
  player_id uuid not null,
  period text not null check (period in ('daily', 'weekly')),
  period_start date not null,
  score bigint not null check (score >= 0),
  achieved_at timestamptz not null default now(),
  primary key (game, player_id, period, period_start),
  foreign key (game, player_id) references leaderboard_private.players (game, player_id) on delete cascade
);

create index players_all_time_rank_idx on leaderboard_private.players (game, all_time_score desc, all_time_at);
create index period_scores_rank_idx on leaderboard_private.period_scores (game, period, period_start, score desc, achieved_at);

alter table leaderboard_private.players enable row level security;
alter table leaderboard_private.period_scores enable row level security;
revoke all on leaderboard_private.players, leaderboard_private.period_scores from public, anon, authenticated;

-- Reset matches both games' existing assumption (Play Games): day starts 07:00 UTC, week starts Sunday 07:00 UTC.
create or replace function leaderboard_private.period_start(p_period text)
returns date language sql stable set search_path = '' as $$
  select case p_period
    when 'daily' then ((now() at time zone 'utc') - interval '7 hours')::date
    when 'weekly' then ((now() at time zone 'utc') - interval '7 hours')::date
                       - extract(dow from ((now() at time zone 'utc') - interval '7 hours'))::int
  end;
$$;

create or replace function leaderboard_private.max_score(p_game text)
returns bigint language sql immutable set search_path = '' as $$
  select case p_game when 'tall_crawl' then 10000000::bigint else 1000000000::bigint end;
$$;

create or replace function leaderboard_private.check_owner(p_game text, p_player_id uuid, p_secret text)
returns boolean language sql stable security definer set search_path = '' as $$
  select exists (
    select 1 from leaderboard_private.players p
    where p.game = p_game and p.player_id = p_player_id
      and p.secret_hash = sha256(convert_to(p_secret, 'UTF8'))
  );
$$;

-- Create the player row (first call) or update name/country (later calls, same secret only).
create or replace function leaderboard_private.upsert_player(p_game text, p_player_id uuid, p_secret text, p_name text, p_country text)
returns void language plpgsql security definer set search_path = '' as $$
declare
  v_name text := btrim(coalesce(p_name, ''));
  v_country text := nullif(upper(btrim(coalesce(p_country, ''))), '');
  v_hash bytea;
begin
  if p_secret is null or char_length(p_secret) < 32 or char_length(p_secret) > 128 then
    raise exception 'invalid secret' using errcode = '22023';
  end if;
  if v_country is not null and v_country !~ '^[A-Z]{2}$' then v_country := null; end if;
  v_hash := sha256(convert_to(p_secret, 'UTF8'));
  insert into leaderboard_private.players as p (game, player_id, secret_hash, display_name, country_code)
  values (p_game, p_player_id, v_hash, v_name, v_country)
  on conflict (game, player_id) do update
    set display_name = excluded.display_name,
        country_code = excluded.country_code,
        updated_at = now()
    where p.secret_hash = v_hash;
  if not found then
    raise exception 'not the owner of this player' using errcode = '42501';
  end if;
end;
$$;

-- Scores only ever go up: all-time best, and the best/total for the current daily and weekly periods.
create or replace function leaderboard_private.submit_scores(p_game text, p_player_id uuid, p_secret text,
  p_all_time bigint, p_daily bigint, p_weekly bigint)
returns void language plpgsql security definer set search_path = '' as $$
declare
  v_max bigint := leaderboard_private.max_score(p_game);
begin
  if not leaderboard_private.check_owner(p_game, p_player_id, p_secret) then
    raise exception 'not the owner of this player' using errcode = '42501';
  end if;
  if coalesce(p_all_time, 0) > v_max or coalesce(p_daily, 0) > v_max or coalesce(p_weekly, 0) > v_max then
    raise exception 'score out of range' using errcode = '22023';
  end if;
  if coalesce(p_all_time, 0) > 0 then
    update leaderboard_private.players
       set all_time_score = p_all_time, all_time_at = now(), updated_at = now()
     where game = p_game and player_id = p_player_id and all_time_score < p_all_time;
  end if;
  if coalesce(p_daily, 0) > 0 then
    insert into leaderboard_private.period_scores as s (game, player_id, period, period_start, score)
    values (p_game, p_player_id, 'daily', leaderboard_private.period_start('daily'), p_daily)
    on conflict (game, player_id, period, period_start) do update
      set score = excluded.score, achieved_at = now() where s.score < excluded.score;
  end if;
  if coalesce(p_weekly, 0) > 0 then
    insert into leaderboard_private.period_scores as s (game, player_id, period, period_start, score)
    values (p_game, p_player_id, 'weekly', leaderboard_private.period_start('weekly'), p_weekly)
    on conflict (game, player_id, period, period_start) do update
      set score = excluded.score, achieved_at = now() where s.score < excluded.score;
  end if;
end;
$$;

-- Top N for a range plus (when outside the Top N) the caller's own row with their real rank.
create or replace function leaderboard_private.get_leaderboard(p_game text, p_range text, p_limit int, p_player_id uuid)
returns table (rank bigint, player_id uuid, display_name text, country_code text, score bigint, is_me boolean)
language sql stable security definer set search_path = '' as $$
  with board as (
    select p.player_id, p.display_name, p.country_code, p.all_time_score as score, p.all_time_at as at
      from leaderboard_private.players p
     where p_range = 'all_time' and p.game = p_game and p.all_time_score > 0
    union all
    select p.player_id, p.display_name, p.country_code, s.score, s.achieved_at
      from leaderboard_private.period_scores s
      join leaderboard_private.players p on p.game = s.game and p.player_id = s.player_id
     where p_range in ('daily', 'weekly') and s.game = p_game and s.period = p_range
       and s.period_start = leaderboard_private.period_start(p_range) and s.score > 0
  ), ranked as (
    select row_number() over (order by b.score desc, b.at asc, b.player_id) as rank,
           b.player_id, b.display_name, b.country_code, b.score, (b.player_id = p_player_id) as is_me
      from board b
  )
  select r.rank, r.player_id, r.display_name, r.country_code, r.score, coalesce(r.is_me, false)
    from ranked r
   where r.rank <= greatest(1, least(coalesce(p_limit, 20), 100)) or r.is_me
   order by r.rank;
$$;

revoke all on all functions in schema leaderboard_private from public, anon, authenticated;
grant usage on schema leaderboard_private to anon, authenticated;
grant execute on function leaderboard_private.upsert_player(text, uuid, text, text, text) to anon, authenticated;
grant execute on function leaderboard_private.submit_scores(text, uuid, text, bigint, bigint, bigint) to anon, authenticated;
grant execute on function leaderboard_private.get_leaderboard(text, text, int, uuid) to anon, authenticated;

-- Public Data API surface (SECURITY INVOKER wrappers).
create or replace function public.lb_upsert_player(p_game text, p_player_id uuid, p_secret text, p_name text, p_country text)
returns void language sql security invoker set search_path = '' as $$
  select leaderboard_private.upsert_player(p_game, p_player_id, p_secret, p_name, p_country);
$$;

create or replace function public.lb_submit_scores(p_game text, p_player_id uuid, p_secret text,
  p_all_time bigint default null, p_daily bigint default null, p_weekly bigint default null)
returns void language sql security invoker set search_path = '' as $$
  select leaderboard_private.submit_scores(p_game, p_player_id, p_secret, p_all_time, p_daily, p_weekly);
$$;

create or replace function public.lb_get_leaderboard(p_game text, p_range text, p_limit int default 20, p_player_id uuid default null)
returns table (rank bigint, player_id uuid, display_name text, country_code text, score bigint, is_me boolean)
language sql stable security invoker set search_path = '' as $$
  select * from leaderboard_private.get_leaderboard(p_game, p_range, p_limit, p_player_id);
$$;

revoke all on function public.lb_upsert_player(text, uuid, text, text, text) from public;
revoke all on function public.lb_submit_scores(text, uuid, text, bigint, bigint, bigint) from public;
revoke all on function public.lb_get_leaderboard(text, text, int, uuid) from public;
grant execute on function public.lb_upsert_player(text, uuid, text, text, text) to anon, authenticated;
grant execute on function public.lb_submit_scores(text, uuid, text, bigint, bigint, bigint) to anon, authenticated;
grant execute on function public.lb_get_leaderboard(text, text, int, uuid) to anon, authenticated;

-- ===== 2. leaderboard_name_no_markup =====
alter table leaderboard_private.players
  add constraint players_display_name_no_markup check (display_name !~ '[<>]');

-- ===== 3. leaderboard_return_player_id =====
drop function if exists public.lb_get_leaderboard(text, text, int, uuid);
drop function if exists leaderboard_private.get_leaderboard(text, text, int, uuid);
-- Top N for a range plus (when outside the Top N) the caller's own row with their real rank.
create or replace function leaderboard_private.get_leaderboard(p_game text, p_range text, p_limit int, p_player_id uuid)
returns table (rank bigint, player_id uuid, display_name text, country_code text, score bigint, is_me boolean)
language sql stable security definer set search_path = '' as $$
  with board as (
    select p.player_id, p.display_name, p.country_code, p.all_time_score as score, p.all_time_at as at
      from leaderboard_private.players p
     where p_range = 'all_time' and p.game = p_game and p.all_time_score > 0
    union all
    select p.player_id, p.display_name, p.country_code, s.score, s.achieved_at
      from leaderboard_private.period_scores s
      join leaderboard_private.players p on p.game = s.game and p.player_id = s.player_id
     where p_range in ('daily', 'weekly') and s.game = p_game and s.period = p_range
       and s.period_start = leaderboard_private.period_start(p_range) and s.score > 0
  ), ranked as (
    select row_number() over (order by b.score desc, b.at asc, b.player_id) as rank,
           b.player_id, b.display_name, b.country_code, b.score, (b.player_id = p_player_id) as is_me
      from board b
  )
  select r.rank, r.player_id, r.display_name, r.country_code, r.score, coalesce(r.is_me, false)
    from ranked r
   where r.rank <= greatest(1, least(coalesce(p_limit, 20), 100)) or r.is_me
   order by r.rank;
$$;

create or replace function public.lb_get_leaderboard(p_game text, p_range text, p_limit int default 20, p_player_id uuid default null)
returns table (rank bigint, player_id uuid, display_name text, country_code text, score bigint, is_me boolean)
language sql stable security invoker set search_path = '' as $$
  select * from leaderboard_private.get_leaderboard(p_game, p_range, p_limit, p_player_id);
$$;

revoke all on function leaderboard_private.get_leaderboard(text, text, int, uuid) from public, anon, authenticated;
grant execute on function leaderboard_private.get_leaderboard(text, text, int, uuid) to anon, authenticated;
revoke all on function public.lb_get_leaderboard(text, text, int, uuid) from public;
grant execute on function public.lb_get_leaderboard(text, text, int, uuid) to anon, authenticated;

-- ===== 4. leaderboard_avatar_url =====
alter table leaderboard_private.players add column if not exists avatar_url text
  constraint players_avatar_url_https check (avatar_url is null or (avatar_url ~ '^https://' and char_length(avatar_url) <= 600 and avatar_url !~ '[[:space:]<>"]'));

drop function if exists public.lb_upsert_player(text, uuid, text, text, text);
drop function if exists leaderboard_private.upsert_player(text, uuid, text, text, text);
drop function if exists public.lb_get_leaderboard(text, text, int, uuid);
drop function if exists leaderboard_private.get_leaderboard(text, text, int, uuid);

-- Create the player row (first call) or update name/country/avatar (later calls, same secret only).
create or replace function leaderboard_private.upsert_player(p_game text, p_player_id uuid, p_secret text, p_name text, p_country text, p_avatar_url text)
returns void language plpgsql security definer set search_path = '' as $$
declare
  v_name text := btrim(coalesce(p_name, ''));
  v_country text := nullif(upper(btrim(coalesce(p_country, ''))), '');
  v_avatar text := nullif(btrim(coalesce(p_avatar_url, '')), '');
  v_hash bytea;
begin
  if p_secret is null or char_length(p_secret) < 32 or char_length(p_secret) > 128 then
    raise exception 'invalid secret' using errcode = '22023';
  end if;
  if v_country is not null and v_country !~ '^[A-Z]{2}$' then v_country := null; end if;
  if v_avatar is not null and (v_avatar !~ '^https://' or char_length(v_avatar) > 600 or v_avatar ~ '[[:space:]<>"]') then v_avatar := null; end if;
  v_hash := sha256(convert_to(p_secret, 'UTF8'));
  insert into leaderboard_private.players as p (game, player_id, secret_hash, display_name, country_code, avatar_url)
  values (p_game, p_player_id, v_hash, v_name, v_country, v_avatar)
  on conflict (game, player_id) do update
    set display_name = excluded.display_name,
        country_code = excluded.country_code,
        avatar_url = excluded.avatar_url,
        updated_at = now()
    where p.secret_hash = v_hash;
  if not found then
    raise exception 'not the owner of this player' using errcode = '42501';
  end if;
end;
$$;

create or replace function leaderboard_private.get_leaderboard(p_game text, p_range text, p_limit int, p_player_id uuid)
returns table (rank bigint, player_id uuid, display_name text, country_code text, avatar_url text, score bigint, is_me boolean)
language sql stable security definer set search_path = '' as $$
  with board as (
    select p.player_id, p.display_name, p.country_code, p.avatar_url, p.all_time_score as score, p.all_time_at as at
      from leaderboard_private.players p
     where p_range = 'all_time' and p.game = p_game and p.all_time_score > 0
    union all
    select p.player_id, p.display_name, p.country_code, p.avatar_url, s.score, s.achieved_at
      from leaderboard_private.period_scores s
      join leaderboard_private.players p on p.game = s.game and p.player_id = s.player_id
     where p_range in ('daily', 'weekly') and s.game = p_game and s.period = p_range
       and s.period_start = leaderboard_private.period_start(p_range) and s.score > 0
  ), ranked as (
    select row_number() over (order by b.score desc, b.at asc, b.player_id) as rank,
           b.player_id, b.display_name, b.country_code, b.avatar_url, b.score, (b.player_id = p_player_id) as is_me
      from board b
  )
  select r.rank, r.player_id, r.display_name, r.country_code, r.avatar_url, r.score, coalesce(r.is_me, false)
    from ranked r
   where r.rank <= greatest(1, least(coalesce(p_limit, 20), 100)) or r.is_me
   order by r.rank;
$$;

create or replace function public.lb_upsert_player(p_game text, p_player_id uuid, p_secret text, p_name text, p_country text, p_avatar_url text default null)
returns void language sql security invoker set search_path = '' as $$
  select leaderboard_private.upsert_player(p_game, p_player_id, p_secret, p_name, p_country, p_avatar_url);
$$;

create or replace function public.lb_get_leaderboard(p_game text, p_range text, p_limit int default 20, p_player_id uuid default null)
returns table (rank bigint, player_id uuid, display_name text, country_code text, avatar_url text, score bigint, is_me boolean)
language sql stable security invoker set search_path = '' as $$
  select * from leaderboard_private.get_leaderboard(p_game, p_range, p_limit, p_player_id);
$$;

revoke all on function leaderboard_private.upsert_player(text, uuid, text, text, text, text) from public, anon, authenticated;
revoke all on function leaderboard_private.get_leaderboard(text, text, int, uuid) from public, anon, authenticated;
grant execute on function leaderboard_private.upsert_player(text, uuid, text, text, text, text) to anon, authenticated;
grant execute on function leaderboard_private.get_leaderboard(text, text, int, uuid) to anon, authenticated;
revoke all on function public.lb_upsert_player(text, uuid, text, text, text, text) from public;
revoke all on function public.lb_get_leaderboard(text, text, int, uuid) from public;
grant execute on function public.lb_upsert_player(text, uuid, text, text, text, text) to anon, authenticated;
grant execute on function public.lb_get_leaderboard(text, text, int, uuid) to anon, authenticated;
