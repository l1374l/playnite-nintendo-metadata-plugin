# Playnite Nintendo Metadata Plugin

## About

Playnite metadata extension for retrieving data from Nintendo stores. Currently supports
- [USA store](https://www.nintendo.com/us/)
- [UK store](https://www.nintendo.co.uk/)
- [Japan store](https://www.nintendo.co.jp)
- [Asia (Singapore) store](http://www.nintendo.com/sg)
- [Hong Kong store](https://www.nintendo.com/hk/software/switch)

## Hong Kong metadata

Install the `.pext` from this fork's Releases and restart Playnite. Under **Add-ons → Extension settings → Metadata Sources → Nintendo Metadata**, set **Default Nintendo Store Region** to **Hong Kong (香港)**.

The Hong Kong catalog covers Nintendo Switch and Nintendo Switch 2. Search by the official Hong Kong title for the broadest coverage. The catalog also matches some Simplified Chinese and English titles.

## TODO

- [ ] Use LibHac to extract name to query with Nintendo API
- [ ] Option for image size
- [ ] Suppport for more regions
- [x] Add CI/CD
- [ ] Refactor

## Credits

- [PlayNite](https://github.com/JosefNemec/Playnite) for creating Playnite.
- [nintendo-switch-eshop](https://github.com/favna/nintendo-switch-eshop) provides findings on using Nintendo APIs.
