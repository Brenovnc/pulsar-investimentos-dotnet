"""Pulsar Function that evaluates the price rule of ONE price subscription.

The API deploys one instance per subscription; its userConfig carries subscription_id, user_id, asset, rule
(gte/lte) and target_price. Input: raw-opportunities. Output: alerts-price. Logs: function-logs.

It fires only on a CROSSING (the previous price on the other side of the target and the new price satisfying the
rule), so it needs no state of its own: the ingestor sends previous_price with every quote.
"""

import hashlib
import json
from decimal import Decimal, InvalidOperation

try:
    from pulsar import Function
except ImportError:  # the tests run without the Pulsar client installed
    Function = object


def alert_id(subscription_id, quote_id):
    """Same algorithm as Shared.Alerts.AlertIds: a redelivered quote produces the same id."""
    return hashlib.sha256(f"{subscription_id}:{quote_id}".encode("utf-8")).hexdigest()


def crossed(rule, target, previous_price, price):
    if previous_price is None:  # first quote of the asset: nothing to cross from
        return False
    if rule == "gte":
        return previous_price < target <= price
    if rule == "lte":
        return previous_price > target >= price
    raise ValueError(f"unknown rule {rule!r}")


def evaluate(config, quote):
    """Returns the alert (a dict) when this quote crosses the subscription's target, otherwise None."""
    if quote.get("asset") != config["asset"]:
        return None

    target = to_decimal(config["target_price"])
    price = to_decimal(quote["price"])
    previous_price = to_decimal(quote.get("previous_price"))
    if not crossed(config["rule"], target, previous_price, price):
        return None

    return {
        "alert_id": alert_id(config["subscription_id"], quote["quote_id"]),
        "user_id": config["user_id"],
        "subscription_id": config["subscription_id"],
        "asset": config["asset"],
        "price": float(price),
        "quote_id": quote["quote_id"],
        "timestamp": quote["timestamp"],
        "source": quote["source"],
        "rule": config["rule"],
        "target_price": float(target),
        "previous_price": float(previous_price),
    }


def to_decimal(value):
    # Decimal keeps "price equal to the target" exact (no float rounding).
    return None if value is None else Decimal(str(value))


class PriceAlertFunction(Function):
    def process(self, input, context):
        log = context.get_logger()
        config = context.get_user_config_map()
        try:
            quote = json.loads(input, parse_float=Decimal)
            if quote.get("asset") != config["asset"]:
                return None
            alert = evaluate(config, quote)
        except (ValueError, KeyError, TypeError, AttributeError, InvalidOperation) as error:
            # Raising would make the runtime nack the message and redeliver it forever.
            log.warning("skipping unreadable quote: %r", error)
            return None

        if alert is None:
            log.info("%s %s (previous %s): no %s %s crossing",
                     quote["asset"], quote["price"], quote.get("previous_price"), config["rule"], config["target_price"])
            return None

        log.info("ALERT %s: %s %s -> %s crossed %s %s (quote %s)",
                 alert["alert_id"], alert["asset"], alert["previous_price"], alert["price"],
                 alert["rule"], alert["target_price"], alert["quote_id"])
        return json.dumps(alert)
