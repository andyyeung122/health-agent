#!/bin/sh
# Do the savings sources still answer in the shape the app reads? (spec: savings-finder)
# By hand only, never in CI: it calls the real public sites, with fixed example searches.
#   sh scripts/check-savings-sources.sh
set -u

AGENT="savings-lookup/1.0 (.NET HttpClient; public data lookup)"
CLIENT="$(dirname "$0")/../ApplicationServer/WebAPI/WebAPI/Savings/CmsClient.cs"
constant() { sed -n "s/.*const string $1 = \"\\([^\"]*\\)\".*/\\1/p" "$CLIENT"; }
HOSPITALS=$(constant HospitalDataset)
CHARGES=$(constant ChargesDataset)
[ -n "$HOSPITALS" ] && [ -n "$CHARGES" ] || { echo "dataset ids not found in CmsClient.cs"; exit 1; }
failed=0

# get URL [JSON body]: the answer, or nothing when the site fails. -g: CMS's filter[...] is not a curl pattern.
get() {
  if [ $# -gt 1 ]; then
    curl -gfsS -m 20 -A "$AGENT" -H 'Content-Type: application/json' -d "$2" "$1"
  else
    curl -gfsS -m 20 -A "$AGENT" "$1"
  fi
}

# check NAME ANSWER PATTERN...: every pattern must be in the answer.
check() {
  name=$1 answer=$2
  shift 2
  for pattern; do
    if ! printf '%s' "$answer" | grep -Eq "$pattern"; then
      echo "CHANGED  $name: no match for $pattern"
      failed=1
      return
    fi
  done
  echo "fine     $name"
}

check "Medicare hospitals, date" "$(get "https://data.cms.gov/provider-data/api/1/metastore/schemas/dataset/items/$HOSPITALS")" \
  '"modified": ?"[0-9]{4}-'
check "Medicare hospitals" "$(get "https://data.cms.gov/provider-data/api/1/datastore/query/$HOSPITALS/0" \
  '{"conditions":[{"property":"facility_name","operator":"like","value":"%rush%"},{"property":"state","operator":"=","value":"IL"}],"properties":["facility_name","citytown","telephone_number","hospital_ownership"],"limit":3,"schema":false,"query":false}')" \
  '"facility_name": ?"[^"]' '"citytown": ?"' '"telephone_number": ?' '"hospital_ownership": ?"Voluntary non-profit'
check "Medicare charges" "$(get "https://data.cms.gov/data-api/v1/dataset/$CHARGES/data?filter[HCPCS_Cd]=73721&size=500")" \
  '"Rndrng_Prvdr_Geo_Lvl": ?"State"' '"Rndrng_Prvdr_Geo_Lvl": ?"National"' '"Rndrng_Prvdr_Geo_Desc": ?"Illinois"' '"HCPCS_Desc": ?"' \
  '"Place_Of_Srvc": ?"F"' '"Place_Of_Srvc": ?"O"' '"Avg_Sbmtd_Chrg": ?"[0-9]' '"Avg_Mdcr_Alowd_Amt": ?"[0-9]'

RXNAV=https://rxnav.nlm.nih.gov/REST
check "RxNorm version" "$(get "$RXNAV/version.json")" '"version": ?"[0-9]{2}-[A-Z][a-z]{2}-[0-9]{4}"'
check "RxNorm search" "$(get "$RXNAV/approximateTerm.json?term=advil%20200%20mg%20tablet&maxEntries=20&option=1")" \
  '"approximateGroup"' '"candidate"' '"rxcui": ?"[0-9]' '"score": ?"[0-9]' '"rank": ?"1"'
# 310965: ibuprofen 200 MG Oral Tablet
check "RxNorm product" "$(get "$RXNAV/rxcui/310965/properties.json")" '"tty": ?"SCD"'
check "RxNorm related names" "$(get "$RXNAV/rxcui/310965/related.json?tty=SCD+BN")" \
  '"conceptGroup"' '"tty": ?"BN"' '"conceptProperties"' '"name": ?"Advil"'
codes=$(get "$RXNAV/rxcui/310965/ndcs.json")
check "RxNorm product codes" "$codes" '"ndcGroup"' '"ndcList"' '"ndc": ?\["[0-9]{11}"'

found=$(get "https://data.medicaid.gov/api/1/search?fulltext=NADAC&page-size=50")
check "NADAC list" "$found" '"title": ?"NADAC \(National Average Drug Acquisition Cost\) 20[0-9]{2}", ?"identifier": ?"'
# Like the app: the newest year, or the one before while the new one is still empty.
ndcs=$(printf '%s' "$codes" | grep -Eo '"[0-9]{11}"' | paste -sd, -)
prices=""
for dataset in $(printf '%s' "$found" | grep -Eo 'Acquisition Cost\) 20[0-9]{2}", ?"identifier": ?"[^"]+' | sort -r | head -n 2 | sed 's/.*"//'); do
  prices=$(get "https://data.medicaid.gov/api/1/datastore/query/$dataset/0" \
    "{\"conditions\":[{\"property\":\"ndc\",\"operator\":\"in\",\"value\":[$ndcs]}],\"properties\":[\"nadac_per_unit\",\"pricing_unit\",\"as_of_date\"],\"sorts\":[{\"property\":\"as_of_date\",\"order\":\"desc\"}],\"limit\":5,\"schema\":false,\"query\":false}")
  printf '%s' "$prices" | grep -q '"as_of_date"' && break
done
check "NADAC prices" "$prices" '"nadac_per_unit": ?"[0-9.]+"' '"pricing_unit": ?"EA"' '"as_of_date": ?"[0-9]{4}-[0-9]{2}-[0-9]{2}"'

exit $failed
