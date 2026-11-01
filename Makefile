.PHONY: verify bootstrap api web mobile desktop docs

bootstrap:
	python3 scripts/verify.py --scope bootstrap

verify:
	python3 scripts/verify.py --scope all

api:
	python3 scripts/verify.py --scope api

web:
	python3 scripts/verify.py --scope web

mobile:
	python3 scripts/verify.py --scope mobile

desktop:
	python3 scripts/verify.py --scope desktop

docs:
	python3 scripts/export_docs.py --check
