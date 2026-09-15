#!/usr/bin/env python3
"""Generate a customers CSV. Usage: gen_customers.py <rows> <invalid_percent> > customers.csv"""
import random
import sys

rows = int(sys.argv[1]) if len(sys.argv) > 1 else 1_000_000
bad_pct = float(sys.argv[2]) if len(sys.argv) > 2 else 2.0
random.seed(42)

cities = ["Riyadh", "Jeddah", "Dammam", "Makkah", "Madinah", "Abha", "Tabuk"]
out = sys.stdout
out.write("name,email,phonenumber,city\n")

third = bad_pct / 3
for i in range(1, rows + 1):
    r = random.random() * 100
    phone = f"05{i % 100000000:08d}"
    city = cities[i % len(cities)]
    if r < third:
        out.write(f",user{i}@example.com,{phone},{city}\n")                 # NAME_REQUIRED
    elif r < 2 * third:
        out.write(f"User {i},not-an-email,{phone},{city}\n")               # EMAIL_INVALID
    elif r < bad_pct:
        out.write(f"User {i},user{i}@example.com,abc,{city},extra\n")      # COLUMN_COUNT
    else:
        out.write(f"User {i},user{i}@example.com,{phone},{city}\n")
