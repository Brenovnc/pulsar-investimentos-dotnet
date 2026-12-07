import json
import os
import sys
from decimal import Decimal

import pytest

sys.path.insert(0, os.path.join(os.path.dirname(__file__), ".."))

from alert_function import PriceAlertFunction, alert_id, evaluate  # noqa: E402

SUBSCRIPTION_ID = "0193a5b0-7c1e-7000-8000-000000000001"
QUOTE_ID = "0193a5b07c1e70008000000000000abc"


def config(rule="gte", target="40.5"):
    return {
        "subscription_id": SUBSCRIPTION_ID,
        "user_id": "user-1",
        "asset": "PETR4",
        "rule": rule,
        "target_price": target,
    }


def quote(price, previous_price, asset="PETR4"):
    return {
        "quote_id": QUOTE_ID,
        "asset": asset,
        "price": Decimal(str(price)),
        "previous_price": None if previous_price is None else Decimal(str(previous_price)),
        "timestamp": "2026-12-06T13:00:00+00:00",
        "source": "manual",
    }


@pytest.mark.parametrize("previous, price, fires", [
    (40, 41, True),        # crosses upwards
    (40, 40.5, True),      # reaches the target exactly
    (41, 42, False),       # already above: no crossing
    (40.5, 41, False),     # previous already satisfied the rule
    (41, 40, False),       # moves away (downwards)
    (40, 40.4, False),     # rises but stays below
])
def test_gte_fires_only_on_upward_crossing(previous, price, fires):
    assert (evaluate(config("gte"), quote(price, previous)) is not None) == fires


@pytest.mark.parametrize("previous, price, fires", [
    (41, 40, True),        # crosses downwards
    (41, 40.5, True),      # reaches the target exactly
    (40, 39, False),       # already below: no crossing
    (40.5, 40, False),     # previous already satisfied the rule
    (40, 41, False),       # moves away (upwards)
    (41, 40.6, False),     # falls but stays above
])
def test_lte_fires_only_on_downward_crossing(previous, price, fires):
    assert (evaluate(config("lte"), quote(price, previous)) is not None) == fires


@pytest.mark.parametrize("rule, prices, firing", [
    # 39 -> 41 crosses; 42 stays above; 39 goes back below; 41 crosses again; 41 again is not a crossing
    ("gte", [39, 41, 42, 39, 41, 41], [1, 4]),
    ("lte", [41, 39, 38, 41, 39, 39], [1, 4]),
    # touching the target exactly counts, and leaving and touching again fires again
    ("gte", [40, 40.5, 40, 40.5], [1, 3]),
])
def test_the_same_subscription_fires_again_on_every_new_crossing(rule, prices, firing):
    # The function keeps no state: each quote carries the previous price, as the ingestor sends it.
    fired = [i for i in range(1, len(prices)) if evaluate(config(rule), quote(prices[i], prices[i - 1])) is not None]
    assert fired == firing


def test_each_crossing_gets_its_own_alert_id():
    first = evaluate(config("gte"), {**quote(41, 40), "quote_id": "q1"})
    second = evaluate(config("gte"), {**quote(41, 40), "quote_id": "q2"})
    redelivered = evaluate(config("gte"), {**quote(41, 40), "quote_id": "q1"})
    assert first["alert_id"] != second["alert_id"]
    assert first["alert_id"] == redelivered["alert_id"]  # a redelivered quote: the same alert, discarded downstream


@pytest.mark.parametrize("rule", ["gte", "lte"])
def test_first_quote_without_previous_price_never_fires(rule):
    assert evaluate(config(rule), quote(40.5, None)) is None


def test_other_assets_are_ignored():
    assert evaluate(config("gte"), quote(41, 40, asset="VALE3")) is None


def test_alert_carries_the_subscription_and_the_quote():
    alert = evaluate(config("gte"), quote(41, 40))
    assert alert == {
        "alert_id": alert_id(SUBSCRIPTION_ID, QUOTE_ID),
        "user_id": "user-1",
        "subscription_id": SUBSCRIPTION_ID,
        "asset": "PETR4",
        "price": 41.0,
        "quote_id": QUOTE_ID,
        "timestamp": "2026-12-06T13:00:00+00:00",
        "source": "manual",
        "rule": "gte",
        "target_price": 40.5,
        "previous_price": 40.0,
    }


def test_alert_id_is_deterministic_and_matches_the_dotnet_implementation():
    # Same vector as AlertIdsTests in C#.
    expected = "a0ca9b5ccc6a56b0d47c4ea49e4bfc6a821df26a85ca6d9fa80cedc05b74cf60"
    assert alert_id(SUBSCRIPTION_ID, QUOTE_ID) == expected
    assert alert_id(SUBSCRIPTION_ID, "another-quote") != expected


class FakeLogger:
    def __init__(self):
        self.lines = []

    def info(self, message, *args):
        self.lines.append(message % args)

    warning = info


class FakeContext:
    def __init__(self, user_config):
        self.logger = FakeLogger()
        self.user_config = user_config

    def get_logger(self):
        return self.logger

    def get_user_config_map(self):
        return self.user_config


def test_process_reads_the_wire_format_and_returns_json():
    context = FakeContext(config("gte", "40.5"))
    payload = b'{"quote_id":"q1","asset":"PETR4","price":40.5,"previous_price":40.25,' \
              b'"timestamp":"2026-12-06T13:00:00+00:00","source":"simulated"}'
    alert = json.loads(PriceAlertFunction().process(payload, context))
    assert alert["price"] == 40.5 and alert["previous_price"] == 40.25
    assert context.logger.lines[0].startswith("ALERT ")


def test_process_skips_unreadable_quotes_without_raising():
    context = FakeContext(config())
    assert PriceAlertFunction().process(b"not json", context) is None
    assert PriceAlertFunction().process(b'{"asset":"PETR4"}', context) is None
    assert len(context.logger.lines) == 2
