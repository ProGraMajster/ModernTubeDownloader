# Format availability

The typed VOD option can request selected-format checks or disable explicit checks. Leaving the option unset keeps the pinned runtime's defaults. Availability is evaluated as part of the current native invocation. There is no persisted cache or guarantee that a later request will succeed.

Checking the whole catalog can issue many requests. The local Expert route permits it only within the utility deadline and bounded output contract. On the synthetic single-format HTTP source it made two requests per runtime and took approximately 1.9 to 2.5 seconds including native startup. The normal worker leaves all-format checks unavailable. Multiple formats with delayed or unavailable responses still require separate fixtures and a request budget before enabling all-format checks in the download editor.
